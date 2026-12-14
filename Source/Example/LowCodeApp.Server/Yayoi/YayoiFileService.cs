using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.Extras.Server.FileManagement;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Match;
using LowCodeApp.Server.Extras;
using LowCodeApp.Server.Infrastructure;
using System.IO.Compression;

namespace LowCodeApp.Server.Yayoi
{
    /// <summary>
    /// 弥生販売のファイルの取込 (検査 → 取込結果のモジュールへ保存) と、弥生販売の受注の取込ファイル・弥生会計 Next の仕訳のファイルの作成。
    /// 読み書きはログインしているユーザーの権限で本体の ModuleDataIO を通す。失敗は例外にせず、結果 (取込・出力のレコードの状態と文言) で返す。
    /// 保存の失敗の文言は、ほかの保存と同じ方針 (ExceptionHandlerUtils。DB の例外の原文は開発時だけ) にしてから画面とレコードに出す。
    /// </summary>
    sealed class YayoiFileService
    {
        //モジュール名 (Example/Design)
        public const string ImportModule = "HanbaiImport";
        public const string CustomerModule = "HanbaiCustomer";
        public const string ProductModule = "HanbaiProduct";
        public const string SlipLineModule = "HanbaiSlipLine";
        public const string SalesOrderModule = "SalesOrder";
        public const string SalesOrderLineModule = "SalesOrderLine";
        public const string MappingModule = "KaikeiMapping";
        public const string ExportModule = "FileExport";

        //取込の種類 (Enums/取込の種類) と出力の種類 (Enums/出力の種類)
        public const string KindCustomers = "得意先台帳";
        public const string KindProducts = "商品台帳";
        public const string KindOrders = "受注明細";
        public const string KindSales = "売上明細";
        public const string KindOrderFile = "受注取込ファイル";
        public const string KindJournal = "仕訳";

        //取込・出力の状態
        public const string StatusDone = "取込済";
        public const string StatusCreated = "作成済";
        public const string StatusError = "エラー";

        //受注の取込ファイルの伝票の既定 (Example の作り物の値。実際の値は弥生販売の設定に合わせる)
        const int TradeType = 1;
        const int TaxTransfer = 1;
        const int AmountRounding = 1;
        const int TaxRounding = 1;
        const int LineTypeNormal = 1;

        readonly ModuleDataIO _io;
        readonly HttpContext _context;

        public YayoiFileService(ModuleDataIO io, HttpContext context)
        {
            _io = io;
            _context = context;
        }

        /// <summary>結果 (画面には取込・出力のレコードの状態と文言で出る)。</summary>
        public sealed record Result(bool IsSucceeded, string Message);

        /// <summary>出力のファイル (ダウンロード用)。</summary>
        public sealed record OutputFile(byte[] Content, string FileName, string ContentType);

        // ---------- 取込 ----------

        /// <summary>
        /// 取込のレコード (HanbaiImport) のファイルを検査し、通れば行を取込結果のモジュールに保存する (行の保存とレコードの更新は 1 つのトランザクション)。
        /// 通らなければレコードを「エラー」にして、行・列・理由を文言に入れる。同じ中身のファイルを取り込み済みなら断る。
        /// 同時に取り込んでも二度目は保存で落ちる: 同じレコードはレコードの楽観ロック (行の保存ごとロールバック)、
        /// 別のレコードの同じ中身は表の一意インデックス (種類・ハッシュ。取込済の行だけ)。下の確かめは、ふつうの二度目に分かりやすい文言を出すため。
        /// </summary>
        public async Task<Result> ImportAsync(string? id)
        {
            var record = await ModuleRows.FindAsync(_io, ImportModule, id);
            if (record == null) return new(false, "取込のレコードがありません。");
            if (ModuleRows.Text(record, "Status") == StatusDone) return new(false, "このレコードは取り込み済みです。");

            var content = await ReadFileAsync(record);
            if (content == null) return await FailImportAsync(record, "ファイルがありません。ファイルを選んで保存してから取り込んでください。", null);

            var kind = ModuleRows.Text(record, "Kind");
            var (hash, count, total, errors, rows) = kind switch
            {
                KindCustomers => ReadCustomers(content),
                KindProducts => ReadProducts(content),
                KindOrders => ReadSlipLines(content, isOrder: true),
                KindSales => ReadSlipLines(content, isOrder: false),
                _ => (string.Empty, 0, 0m, new List<YayoiFileError>(), new List<Dictionary<string, FieldDataBase>>()),
            };
            if (string.IsNullOrEmpty(hash)) return await FailImportAsync(record, "取込の種類を選んでください。", null);
            if (errors.Count != 0) return await FailImportAsync(record, "ファイルに誤りがあります。" + Environment.NewLine + YayoiErrorText.ToText(errors), hash);

            //同じ中身のファイルの二度目の取込を断る
            if (await IsImportedAsync(kind, hash, ModuleRows.Text(record, "Id")))
                return await FailImportAsync(record, "同じ内容のファイルは取り込み済みです。", hash);

            var targetModule = kind switch { KindCustomers => CustomerModule, KindProducts => ProductModule, _ => SlipLineModule };
            var recordId = ModuleRows.Text(record, "Id");
            var submit = rows.Select(e =>
            {
                e["Import"] = ModuleRows.LinkValue(recordId);
                return ModuleRows.Add(targetModule, e);
            }).ToList();
            submit.Add(ModuleRows.Update(record, new()
            {
                ["Status"] = ModuleRows.TextValue(StatusDone),
                ["RecordCount"] = ModuleRows.NumberValue(count),
                ["TotalAmount"] = ModuleRows.NumberValue(kind is KindOrders or KindSales ? total : null),
                ["ContentHash"] = ModuleRows.TextValue(hash),
                ["Message"] = ModuleRows.TextValue($"{count} 件を取り込みました。"),
                ["ImportedAt"] = ModuleRows.DateTimeValue(DateTime.Now),
            }));
            var results = await _io.SubmitWithTransactionAsync(submit);
            if (results.FirstOrDefault(e => !string.IsNullOrEmpty(e.ExceptionMessage)) is { } failed)
            {
                results.ToClientMessage(_context);
                //同時に取り込んだほかの操作が先に済ませた (楽観ロック・一意インデックスで落ちた) ときは、読み直して分かる文言にする
                var current = await ModuleRows.FindAsync(_io, ImportModule, recordId);
                if (current == null) return new(false, "取込のレコードがありません。");
                if (ModuleRows.Text(current, "Status") == StatusDone) return new(false, "このレコードはほかの操作で取り込み済みです。");
                if (await IsImportedAsync(kind, hash, recordId)) return await FailImportAsync(current, "同じ内容のファイルは取り込み済みです。", hash);
                return await FailImportAsync(current, "保存できませんでした: " + failed.ExceptionMessage, hash);
            }
            return new(true, $"{count} 件を取り込みました。");
        }

        async Task<Result> FailImportAsync(ModuleData record, string message, string? hash)
        {
            await _io.SubmitWithTransactionAsync([ModuleRows.Update(record, new()
            {
                ["Status"] = ModuleRows.TextValue(StatusError),
                ["ContentHash"] = ModuleRows.TextValue(hash),
                ["Message"] = ModuleRows.TextValue(message),
                ["ImportedAt"] = ModuleRows.DateTimeValue(DateTime.Now),
            })]);
            return new(false, message);
        }

        async Task<bool> IsImportedAsync(string kind, string hash, string exceptId)
        {
            var condition = new SearchCondition
            {
                ModuleName = ImportModule,
                Condition = new MultiMatchCondition
                {
                    Children =
                    [
                        new FieldValueMatchCondition { SearchTargetVariable = "Kind.Value", Value = new StringValue { Value = kind } },
                        new FieldValueMatchCondition { SearchTargetVariable = "ContentHash.Value", Value = new StringValue { Value = hash } },
                        new FieldValueMatchCondition { SearchTargetVariable = "Status.Value", Value = new StringValue { Value = StatusDone } },
                    ],
                },
            };
            return (await ModuleRows.ReadAllAsync(_io, condition)).Any(e => ModuleRows.Text(e, "Id") != exceptId);
        }

        //取込のレコードの FileField のファイル (本体のダウンロードと同じ読み方。権限は本体が見る)
        async Task<byte[]?> ReadFileAsync(ModuleData record)
        {
            if (!record.Fields.TryGetValue("File", out var field) || field is not FileFieldData { FileGuid: not null }) return null;
            var location = await _io.FileFieldDataIO.GetFileLocation(ImportModule, ModuleRows.Text(record, "Id"), "File");
            await using var stream = await StorageAccess.OpenReadAsync(FileStorageTable.Storages, location);
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory);
            return memory.ToArray();
        }

        static (string, int, decimal, List<YayoiFileError>, List<Dictionary<string, FieldDataBase>>) ReadCustomers(byte[] content)
        {
            var result = YayoiHanbaiReader.ReadCustomers(content);
            var rows = result.Content?.Rows.Select(e => new Dictionary<string, FieldDataBase>
            {
                ["Code"] = ModuleRows.TextValue(e.Code),
                ["Name"] = ModuleRows.TextValue(e.Name),
                ["Kana"] = ModuleRows.TextValue(e.Kana),
                ["PostalCode"] = ModuleRows.TextValue(e.PostalCode),
                ["Address1"] = ModuleRows.TextValue(e.Address1),
                ["Address2"] = ModuleRows.TextValue(e.Address2),
                ["Tel"] = ModuleRows.TextValue(e.Tel),
            }).ToList() ?? [];
            return (result.ContentHash, result.RecordCount, 0m, result.Errors.ToList(), rows);
        }

        static (string, int, decimal, List<YayoiFileError>, List<Dictionary<string, FieldDataBase>>) ReadProducts(byte[] content)
        {
            var result = YayoiHanbaiReader.ReadProducts(content);
            var rows = result.Content?.Rows.Select(e => new Dictionary<string, FieldDataBase>
            {
                ["Code"] = ModuleRows.TextValue(e.Code),
                ["Name"] = ModuleRows.TextValue(e.Name),
                ["Kana"] = ModuleRows.TextValue(e.Kana),
                ["ModelNumber"] = ModuleRows.TextValue(e.ModelNumber),
                ["Unit"] = ModuleRows.TextValue(e.Unit),
                ["TaxCategory"] = ModuleRows.NumberValue(e.TaxCategory),
            }).ToList() ?? [];
            return (result.ContentHash, result.RecordCount, 0m, result.Errors.ToList(), rows);
        }

        static (string, int, decimal, List<YayoiFileError>, List<Dictionary<string, FieldDataBase>>) ReadSlipLines(byte[] content, bool isOrder)
        {
            IReadOnlyList<YayoiHanbaiSlipLine>? lines;
            IReadOnlyList<YayoiHanbaiSlip>? slips;
            decimal total;
            string hash;
            int count;
            List<YayoiFileError> errors;
            if (isOrder)
            {
                var result = YayoiHanbaiReader.ReadOrderLines(content);
                (lines, slips, total, hash, count, errors) = (result.Content?.Lines, result.Content?.Slips, result.Content?.TotalAmount ?? 0m, result.ContentHash, result.RecordCount, result.Errors.ToList());
            }
            else
            {
                var result = YayoiHanbaiReader.ReadSalesLines(content);
                (lines, slips, total, hash, count, errors) = (result.Content?.Lines, result.Content?.Slips, result.Content?.TotalAmount ?? 0m, result.ContentHash, result.RecordCount, result.Errors.ToList());
            }
            //伝票の通し番号 (ファイルの中の伝票の順。1 から)。売上は同じ伝票番号の別の伝票があるので、仕訳はこの番号で束ねる。境目が決まらない売上 (Slips が null) は空
            var slipSeq = new Dictionary<YayoiHanbaiSlipLine, int>(ReferenceEqualityComparer.Instance);
            for (var i = 0; i < (slips?.Count ?? 0); i++)
            {
                foreach (var line in slips![i].Lines) slipSeq[line] = i + 1;
            }
            var rows = lines?.Select(e => new Dictionary<string, FieldDataBase>
            {
                ["Kind"] = ModuleRows.SelectValue(isOrder ? "受注" : "売上"),
                ["SlipDate"] = ModuleRows.DateValue(e.SlipDate),
                ["SlipNumber"] = ModuleRows.TextValue(e.SlipNumber),
                ["SlipSeq"] = ModuleRows.NumberValue(slipSeq.TryGetValue(e, out var seq) ? seq : null),
                ["CustomerCode"] = ModuleRows.TextValue(e.CustomerCode),
                ["CustomerName"] = ModuleRows.TextValue(e.CustomerName),
                ["LineNo"] = ModuleRows.NumberValue(e.LineNo),
                ["ProductCode"] = ModuleRows.TextValue(e.ProductCode),
                ["ProductName"] = ModuleRows.TextValue(e.ProductName),
                ["TaxCategory"] = ModuleRows.NumberValue(e.TaxCategory),
                ["Unit"] = ModuleRows.TextValue(e.Unit),
                ["Quantity"] = ModuleRows.NumberValue(e.Quantity),
                ["UnitPrice"] = ModuleRows.NumberValue(e.UnitPrice),
                ["Amount"] = ModuleRows.NumberValue(e.Amount),
                ["DeliveryDueDate"] = ModuleRows.DateValue(e.DeliveryDueDate),
            }).ToList() ?? [];
            return (hash, count, total, errors, rows);
        }

        // ---------- 出力 ----------

        /// <summary>
        /// 出力のレコード (FileExport) の種類のファイルを作って検査し、結果 (件数・合計・ハッシュ、またはエラーの行と理由) をレコードに書く。
        /// ファイルそのものは保存しない (ダウンロードのときに作り直し、ハッシュが同じことを確かめる)。
        /// </summary>
        public async Task<Result> PrepareExportAsync(string? id)
        {
            var record = await ModuleRows.FindAsync(_io, ExportModule, id);
            if (record == null) return new(false, "出力のレコードがありません。");
            var output = await BuildAsync(record);
            var fields = new Dictionary<string, FieldDataBase>
            {
                ["Status"] = ModuleRows.TextValue(output.Errors.Count == 0 ? StatusCreated : StatusError),
                ["RecordCount"] = ModuleRows.NumberValue(output.Count),
                ["TotalAmount"] = ModuleRows.NumberValue(output.Total),
                ["ContentHash"] = ModuleRows.TextValue(output.Hash),
                ["Message"] = ModuleRows.TextValue(output.Errors.Count == 0 ? $"{output.Count} 件のファイルを作りました。" : string.Join(Environment.NewLine, output.Errors)),
                ["ExportedAt"] = ModuleRows.DateTimeValue(DateTime.Now),
            };
            var results = (await _io.SubmitWithTransactionAsync([ModuleRows.Update(record, fields)])).ToClientMessage(_context);
            if (results.FirstOrDefault(e => !string.IsNullOrEmpty(e.ExceptionMessage)) is { } failed) return new(false, "保存できませんでした: " + failed.ExceptionMessage);
            return output.Errors.Count == 0 ? new(true, $"{output.Count} 件のファイルを作りました。") : new(false, string.Join(Environment.NewLine, output.Errors));
        }

        /// <summary>作成済みの出力のファイル。作り直した中身が作成のときと違えば null (作成をやり直してもらう)。</summary>
        public async Task<(OutputFile? File, string Message)> DownloadAsync(string? id)
        {
            var record = await ModuleRows.FindAsync(_io, ExportModule, id);
            if (record == null) return (null, "出力のレコードがありません。");
            if (ModuleRows.Text(record, "Status") != StatusCreated) return (null, "まだファイルを作っていません。");
            var output = await BuildAsync(record);
            if (output.Errors.Count != 0 || output.Hash != ModuleRows.Text(record, "ContentHash"))
                return (null, "作成の後で元のデータが変わりました。もう一度「作成」をしてください。");
            return (output.File, string.Empty);
        }

        sealed record Output(OutputFile? File, string Hash, int Count, decimal Total, List<string> Errors);

        async Task<Output> BuildAsync(ModuleData record)
        {
            var from = ModuleRows.Date(record, "DateFrom");
            var to = ModuleRows.Date(record, "DateTo");
            return ModuleRows.Text(record, "Kind") switch
            {
                KindOrderFile => await BuildOrderFileAsync(from, to),
                KindJournal => await BuildJournalAsync(from, to),
                _ => new Output(null, string.Empty, 0, 0m, ["出力の種類を選んでください。"]),
            };
        }

        static bool InRange(DateOnly? date, DateOnly? from, DateOnly? to)
            => date != null && (from == null || from <= date) && (to == null || date <= to);

        //CLB の受注 (SalesOrder・SalesOrderLine) → 弥生販売の受注の取込ファイル
        async Task<Output> BuildOrderFileAsync(DateOnly? from, DateOnly? to)
        {
            var orders = (await ModuleRows.ReadAllAsync(_io, new SearchCondition { ModuleName = SalesOrderModule, SortConditions = [new() { Variable = "SlipNumber.Value" }] }))
                .Where(e => InRange(ModuleRows.Date(e, "SlipDate"), from, to)).ToList();
            var lines = (await ModuleRows.ReadAllAsync(_io, new SearchCondition { ModuleName = SalesOrderLineModule, SortConditions = [new() { Variable = "LineNo.Value" }] }))
                .GroupBy(e => ModuleRows.Text(e, "Order")).ToDictionary(e => e.Key, e => e.ToList());
            if (orders.Count == 0) return new Output(null, string.Empty, 0, 0m, ["期間の受注がありません。"]);

            //弥生販売の受注の必須の項目のうち、画面で空にできるものを先に確かめる (どの受注のどの明細かを出す)
            var errors = new List<string>();
            var source = new List<YayoiHanbaiOrder>();
            foreach (var order in orders)
            {
                var number = ModuleRows.Text(order, "SlipNumber");
                var orderLines = lines.GetValueOrDefault(ModuleRows.Text(order, "Id")) ?? [];
                var slipDate = ModuleRows.Date(order, "SlipDate");
                var dueDate = ModuleRows.Date(order, "DeliveryDueDate");
                if (dueDate == null) errors.Add($"受注 {number}: 納入期日が空です");
                var converted = new List<YayoiHanbaiOrderLine>();
                for (var i = 0; i < orderLines.Count; i++)
                {
                    var line = orderLines[i];
                    var tax = ModuleRows.Number(line, "TaxCategory");
                    if (tax == null) { errors.Add($"受注 {number} の明細 {i + 1} 行目: 課税区分が空です"); continue; }
                    converted.Add(new YayoiHanbaiOrderLine
                    {
                        LineType = LineTypeNormal,
                        ProductCode = ModuleRows.Text(line, "ProductCode"),
                        ProductName = ModuleRows.Text(line, "ProductName"),
                        TaxCategory = (int)tax.Value,
                        Unit = ModuleRows.Text(line, "Unit"),
                        Quantity = ModuleRows.Number(line, "Quantity"),
                        UnitPrice = ModuleRows.Number(line, "UnitPrice"),
                        Amount = ModuleRows.Number(line, "Amount"),
                    });
                }
                if (slipDate == null || dueDate == null) continue;
                source.Add(new YayoiHanbaiOrder
                {
                    SlipNumber = number,
                    SlipDate = slipDate.Value,
                    CustomerCode = ModuleRows.Text(order, "CustomerCode"),
                    CustomerName = ModuleRows.Text(order, "CustomerName"),
                    TradeType = TradeType,
                    TaxTransfer = TaxTransfer,
                    AmountRounding = AmountRounding,
                    TaxRounding = TaxRounding,
                    DeliveryDueDate = dueDate.Value,
                    Lines = converted,
                });
            }
            if (errors.Count != 0) return new Output(null, string.Empty, 0, 0m, errors);

            var result = YayoiHanbaiWriter.WriteOrders(source);
            if (!result.IsAccepted)
            {
                //SourceIndex・SourceLineIndex は渡した受注・明細の位置
                var messages = result.Errors.Select(e =>
                {
                    var where = e.SourceIndex is { } s && s < source.Count ? $"受注 {source[s].SlipNumber}" + (e.SourceLineIndex is { } l ? $" の明細 {l + 1} 行目" : string.Empty) : "ファイル";
                    return $"{where}: {YayoiErrorText.ToText(e)}";
                }).ToList();
                return new Output(null, string.Empty, 0, 0m, messages);
            }
            return new Output(new OutputFile(result.Content!, "juchu.csv", "text/csv"), result.ContentHash!, result.SlipCount, result.TotalAmount, []);
        }

        //取り込んだ弥生販売の売上明細 (HanbaiSlipLine の売上) → 弥生会計 Next の仕訳 (伝票ごとに、課税区分の対応 KaikeiMapping で勘定科目と税区分を決める)。
        //伝票は (取込・伝票の通し番号) で束ねる (売上は同じ伝票番号の別の伝票があり、取込が違えば同じ番号でも別の伝票)
        async Task<Output> BuildJournalAsync(DateOnly? from, DateOnly? to)
        {
            var sales = (await ModuleRows.ReadAllAsync(_io, new SearchCondition
            {
                ModuleName = SlipLineModule,
                Condition = new FieldValueMatchCondition { SearchTargetVariable = "Kind.Value", Value = new StringValue { Value = "売上" } },
                SortConditions = [new() { Variable = "Import.Value" }, new() { Variable = "SlipSeq.Value" }, new() { Variable = "LineNo.Value" }],
            })).Where(e => InRange(ModuleRows.Date(e, "SlipDate"), from, to)).ToList();
            if (sales.Count == 0) return new Output(null, string.Empty, 0, 0m, ["期間の売上がありません。売上明細を取り込んでください。"]);

            var mappings = (await ModuleRows.ReadAllAsync(_io, new SearchCondition { ModuleName = MappingModule }))
                .Where(e => ModuleRows.Number(e, "TaxCategory") != null)
                .GroupBy(e => ModuleRows.Number(e, "TaxCategory")!.Value).ToDictionary(e => e.Key, e => e.First());

            var errors = new List<string>();
            var journals = new List<YayoiKaikeiJournal>();
            var slips = new List<string>();
            //境目の決まらなかった取込の売上は、どこからどこまでが 1 つの伝票か分からないので仕訳にしない
            foreach (var line in sales.Where(e => ModuleRows.Number(e, "SlipSeq") == null))
                errors.Add($"売上 {ModuleRows.Text(line, "SlipNumber")} の {ModuleRows.Number(line, "LineNo")} 行目: 取り込んだファイルで伝票の境目が決まらなかったので仕訳にできません (ファイルを直して取り込み直してください)");
            foreach (var slip in sales.Where(e => ModuleRows.Number(e, "SlipSeq") != null).GroupBy(e => (ModuleRows.Text(e, "Import"), ModuleRows.Number(e, "SlipSeq"))))
            {
                var first = slip.First();
                var number = ModuleRows.Text(first, "SlipNumber");
                var journalLines = new List<YayoiKaikeiJournalLine>();
                foreach (var group in slip.GroupBy(e => ModuleRows.Number(e, "TaxCategory")))
                {
                    if (group.Key == null || !mappings.TryGetValue(group.Key.Value, out var mapping))
                    {
                        foreach (var line in group)
                            errors.Add($"売上 {number} の {ModuleRows.Number(line, "LineNo")} 行目: 課税区分 {group.Key?.ToString() ?? "(空)"} の勘定科目の対応がありません (仕訳の対応に足してください)");
                        continue;
                    }
                    var amount = group.Sum(e => ModuleRows.Number(e, "Amount") ?? 0m);
                    if (amount != decimal.Truncate(amount))
                    {
                        errors.Add($"売上 {number}: 金額に 1 円未満があります");
                        continue;
                    }
                    var description = $"売上 {number} {ModuleRows.Text(first, "CustomerName")}";
                    journalLines.Add(new YayoiKaikeiJournalLine
                    {
                        Debit = new YayoiKaikeiEntry { Account = ModuleRows.Text(mapping, "DebitAccount"), TaxCategory = ModuleRows.Text(mapping, "DebitTaxCategory"), Amount = (long)amount },
                        Credit = new YayoiKaikeiEntry { Account = ModuleRows.Text(mapping, "CreditAccount"), TaxCategory = ModuleRows.Text(mapping, "CreditTaxCategory"), Amount = (long)amount, PartnerName = ModuleRows.Text(first, "CustomerName") },
                        Description = description,
                    });
                }
                if (journalLines.Count == 0) continue;
                journals.Add(new YayoiKaikeiJournal { Date = ModuleRows.Date(first, "SlipDate")!.Value, Lines = journalLines });
                slips.Add(number);
            }
            if (errors.Count != 0) return new Output(null, string.Empty, 0, 0m, errors);

            var result = YayoiKaikeiJournalWriter.Write(journals);
            if (!result.IsAccepted)
            {
                var messages = result.Errors.Select(e =>
                {
                    var where = e.SourceIndex is { } s && s < slips.Count ? $"売上 {slips[s]}" : "ファイル";
                    return $"{where}: {YayoiErrorText.ToText(e)}";
                }).ToList();
                return new Output(null, string.Empty, 0, 0m, messages);
            }
            var hash = string.Join(",", result.Files.Select(e => e.ContentHash));
            var file = result.Files.Count == 1
                ? new OutputFile(result.Files[0].Content, "shiwake.txt", "text/plain")
                : new OutputFile(Zip(result.Files.Select((e, i) => ($"shiwake-{i + 1}.txt", e.Content))), "shiwake.zip", "application/zip");
            return new Output(file, hash, result.JournalCount, result.DebitTotal, []);
        }

        static byte[] Zip(IEnumerable<(string Name, byte[] Content)> files)
        {
            using var memory = new MemoryStream();
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var (name, content) in files)
                {
                    using var entry = zip.CreateEntry(name).Open();
                    entry.Write(content);
                }
            }
            return memory.ToArray();
        }
    }
}
