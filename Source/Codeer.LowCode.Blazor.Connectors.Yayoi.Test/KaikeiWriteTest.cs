using Codeer.LowCode.Blazor.Connectors.Yayoi.Server;
using Codeer.LowCode.Blazor.Connectors.Yayoi.Test.Harness;
using System.Text;

namespace Codeer.LowCode.Blazor.Connectors.Yayoi.Test
{
    /// <summary>弥生会計 Next の仕訳のインポートファイルを書く。科目・取引先の名前は作り物。</summary>
    public class KaikeiWriteTest
    {
        static YayoiKaikeiEntry Entry(string account, long amount, long? tax = null, string? sub = null, string? partner = null)
            => new() { Account = account, TaxCategory = "課税売上10%", Amount = amount, TaxAmount = tax, SubAccount = sub, PartnerName = partner };

        static YayoiKaikeiJournal Single(long amount = 1100, string? description = "テスト売上", DateOnly? date = null) => new()
        {
            Date = date ?? new DateOnly(2026, 12, 1),
            Lines = [new() { Debit = Entry("売掛金", amount), Credit = Entry("売上高", amount), Description = description }],
        };

        //借方 1 行・貸方 2 行の複数行の仕訳 (3 行)
        static YayoiKaikeiJournal Multi() => new()
        {
            Date = new DateOnly(2026, 12, 2),
            Lines =
            [
                new() { Debit = Entry("売掛金", 3300), Description = "テスト複合" },
                new() { Credit = Entry("売上高", 3000) },
                new() { Credit = Entry("仮受消費税", 300) },
            ],
        };

        static List<List<string>> Rows(YayoiKaikeiFile file) => TestFiles.ReadCsv(file.Content, TestFiles.ShiftJis);

        [Test]
        public void 一行の仕訳の列の位置_公式ページの順()
        {
            var result = YayoiKaikeiJournalWriter.Write([Single()]);
            Assert.That(result.IsAccepted, Is.True, string.Join("\n", result.Errors));
            var row = Rows(result.Files.Single()).Single();
            Assert.That(row, Has.Count.EqualTo(25));
            //公式ページの列 (A=1 … Y=25)
            string C(int no) => row[no - 1];
            Assert.Multiple(() =>
            {
                Assert.That(C(1), Is.EqualTo("2000"), "A 識別フラグ");
                Assert.That(C(2), Is.EqualTo(""), "B 伝票No");
                Assert.That(C(3), Is.EqualTo(""), "C 決算");
                Assert.That(C(4), Is.EqualTo("20261201"), "D 取引日付");
                Assert.That(C(5), Is.EqualTo("売掛金"), "E 借方勘定科目");
                Assert.That(C(8), Is.EqualTo("課税売上10%"), "H 借方税区分");
                Assert.That(C(9), Is.EqualTo("1100"), "I 借方税込金額");
                Assert.That(C(10), Is.EqualTo(""), "J 借方消費税額");
                Assert.That(C(11), Is.EqualTo("売上高"), "K 貸方勘定科目");
                Assert.That(C(15), Is.EqualTo("1100"), "O 貸方税込金額");
                Assert.That(C(17), Is.EqualTo("テスト売上"), "Q 摘要");
                Assert.That(C(22), Is.EqualTo(""), "V 仕訳メモ");
                Assert.That(C(25), Is.EqualTo(""), "Y 調整");
            });
            //最後の項目が空なので行はカンマで終わる (公式ページ: 最後に「,」)
            Assert.That(Encoding.GetEncoding(932).GetString(result.Files[0].Content), Does.EndWith(",\r\n"));
        }

        [Test]
        public void 複数行の仕訳の識別フラグ()
        {
            var result = YayoiKaikeiJournalWriter.Write([Multi()]);
            Assert.That(result.IsAccepted, Is.True, string.Join("\n", result.Errors));
            var rows = Rows(result.Files.Single());
            Assert.That(rows.Select(e => e[0]), Is.EqualTo(new[] { "2110", "2100", "2101" }));
            //貸方だけの行は借方の勘定科目を空、税込金額を 0
            Assert.That(rows[1][5 - 1], Is.EqualTo(""));
            Assert.That(rows[1][9 - 1], Is.EqualTo("0"));
            Assert.That(rows[1][11 - 1], Is.EqualTo("売上高"));
            Assert.That(rows[0][15 - 1], Is.EqualTo("0"));
            //日付は全部の行に書く (弥生会計 Next は 1 行目を使う)
            Assert.That(rows.All(e => e[3] == "20261202"), Is.True);
            //2 行の仕訳は 2110 と 2101
            var two = YayoiKaikeiJournalWriter.Write([new YayoiKaikeiJournal
            {
                Date = new DateOnly(2026, 12, 3),
                Lines = [new() { Debit = Entry("現金", 500) }, new() { Credit = Entry("売上高", 500) }],
            }]);
            Assert.That(Rows(two.Files.Single()).Select(e => e[0]), Is.EqualTo(new[] { "2110", "2101" }));
        }

        [Test]
        public void 取引先名があれば27項目()
        {
            var journal = new YayoiKaikeiJournal
            {
                Date = new DateOnly(2026, 12, 1),
                IsClosingEntry = true,
                Lines = [new() { Debit = Entry("売掛金", 100, 9, sub: "テスト商事", partner: "㈱髙テスト商事"), Credit = Entry("売上高", 100, 9), Memo = "メモ", Sticky = 3 }],
            };
            var result = YayoiKaikeiJournalWriter.Write([journal, Single()]);
            Assert.That(result.IsAccepted, Is.True, string.Join("\n", result.Errors));
            var rows = Rows(result.Files.Single());
            Assert.That(rows.All(e => e.Count == 27), Is.True);
            var row = rows[0];
            Assert.That(row[3 - 1], Is.EqualTo("本決"), "C 決算");
            Assert.That(row[6 - 1], Is.EqualTo("テスト商事"), "F 借方補助科目");
            Assert.That(row[10 - 1], Is.EqualTo("9"), "J 借方消費税額");
            Assert.That(row[16 - 1], Is.EqualTo("9"), "P 貸方消費税額");
            Assert.That(row[22 - 1], Is.EqualTo("メモ"), "V 仕訳メモ");
            Assert.That(row[23 - 1], Is.EqualTo("3"), "W 付箋1");
            Assert.That(row[26 - 1], Is.EqualTo("㈱髙テスト商事"), "Z 借方取引先名");
            Assert.That(row[27 - 1], Is.EqualTo(""), "AA 貸方取引先名");
        }

        [Test]
        public void 貸借の不一致()
        {
            var journal = new YayoiKaikeiJournal
            {
                Date = new DateOnly(2026, 12, 1),
                Lines = [new() { Debit = Entry("売掛金", 1000) }, new() { Credit = Entry("売上高", 999) }],
            };
            var result = YayoiKaikeiJournalWriter.Write([Single(), journal]);
            Assert.That(result.IsAccepted, Is.False);
            Assert.That(result.Files, Is.Empty);
            var error = result.Errors.Single();
            Assert.That(error.Kind, Is.EqualTo(YayoiFileErrorKind.Unbalanced));
            Assert.That(error.SourceIndex, Is.EqualTo(1));
            //1 行の仕訳でも
            var single = new YayoiKaikeiJournal { Date = new DateOnly(2026, 12, 1), Lines = [new() { Debit = Entry("売掛金", 1000), Credit = Entry("売上高", 1001) }] };
            Assert.That(YayoiKaikeiJournalWriter.Write([single]).Errors.Single().Kind, Is.EqualTo(YayoiFileErrorKind.Unbalanced));
        }

        [Test]
        public void 明細の数()
        {
            YayoiKaikeiJournal Lines(int count) => new()
            {
                Date = new DateOnly(2026, 12, 1),
                Lines = Enumerable.Range(0, count).Select(i => i == 0
                    ? new YayoiKaikeiJournalLine { Debit = Entry("売掛金", count - 1) }
                    : new YayoiKaikeiJournalLine { Credit = Entry("売上高", 1) }).ToList(),
            };
            Assert.That(YayoiKaikeiJournalWriter.Write([Lines(100)]).IsAccepted, Is.True);
            var error = YayoiKaikeiJournalWriter.Write([Lines(101)]).Errors.Single();
            Assert.That(error.Kind, Is.EqualTo(YayoiFileErrorKind.TooManyLines));
            Assert.That(error.SourceIndex, Is.EqualTo(0));
            Assert.That(YayoiKaikeiJournalWriter.Write([new YayoiKaikeiJournal { Date = new DateOnly(2026, 12, 1), Lines = [] }]).Errors.Single().Kind,
                Is.EqualTo(YayoiFileErrorKind.NoLines));
        }

        [Test]
        public void 必須の項目()
        {
            var journals = new[]
            {
                //1 行の仕訳に貸方が無い
                new YayoiKaikeiJournal { Date = new DateOnly(2026, 12, 1), Lines = [new() { Debit = Entry("売掛金", 0) }] },
                //勘定科目・税区分が空
                new YayoiKaikeiJournal { Date = new DateOnly(2026, 12, 1), Lines = [new() { Debit = new() { Account = "", TaxCategory = "", Amount = 1 }, Credit = Entry("売上高", 1) }] },
                //複数行で借方も貸方も無い行
                new YayoiKaikeiJournal { Date = new DateOnly(2026, 12, 1), Lines = [new() { Debit = Entry("現金", 1), Credit = Entry("売上高", 1) }, new() { Description = "摘要だけ" }] },
            };
            var errors = YayoiKaikeiJournalWriter.Write(journals).Errors;
            Assert.That(errors.Select(e => (e.Kind, e.SourceIndex, e.SourceLineIndex, e.ColumnNumber)), Is.EqualTo(new (YayoiFileErrorKind, int?, int?, int?)[]
            {
                (YayoiFileErrorKind.RequiredMissing, 0, 0, 11),
                (YayoiFileErrorKind.RequiredMissing, 1, 0, 5),
                (YayoiFileErrorKind.RequiredMissing, 1, 0, 8),
                (YayoiFileErrorKind.RequiredMissing, 2, 1, null),
            }), string.Join("\n", errors));
            Assert.That(errors[1].ColumnName, Is.EqualTo("借方勘定科目"));
        }

        [Test]
        public void 税抜なら消費税額が必須()
        {
            var options = new YayoiKaikeiWriteOptions { TaxMethod = YayoiKaikeiTaxMethod.Exclusive };
            var errors = YayoiKaikeiJournalWriter.Write([Single()], options).Errors;
            Assert.That(errors.Select(e => e.ColumnNumber), Is.EqualTo(new int?[] { 10, 16 }));
            Assert.That(errors.All(e => e.Kind == YayoiFileErrorKind.RequiredMissing), Is.True);
            var ok = new YayoiKaikeiJournal { Date = new DateOnly(2026, 12, 1), Lines = [new() { Debit = Entry("売掛金", 1100, 100), Credit = Entry("売上高", 1100, 100) }] };
            Assert.That(YayoiKaikeiJournalWriter.Write([ok], options).IsAccepted, Is.True);
        }

        [Test]
        public void 長さの上限は切り捨てずエラー()
        {
            Assert.That(YayoiKaikeiJournalWriter.Write([Single(description: new string('摘', 256))]).IsAccepted, Is.True);
            var error = YayoiKaikeiJournalWriter.Write([Single(description: new string('摘', 257))]).Errors.Single();
            Assert.That(error.Kind, Is.EqualTo(YayoiFileErrorKind.TooLong));
            Assert.That(error.ColumnNumber, Is.EqualTo(17));
            Assert.That(error.ColumnName, Is.EqualTo("摘要"));
            //サロゲートペアは 1 文字 (UTF-8 で書くとき)
            var utf8 = new YayoiKaikeiWriteOptions { Encoding = YayoiKaikeiEncoding.Utf8 };
            Assert.That(YayoiKaikeiJournalWriter.Write([Single(description: string.Concat(Enumerable.Repeat("𠮷", 256)))], utf8).IsAccepted, Is.True);

            var journal = new YayoiKaikeiJournal
            {
                Date = new DateOnly(2026, 12, 1),
                Lines =
                [
                    new()
                    {
                        Debit = new() { Account = new string('科', 25), SubAccount = new string('補', 25), Department = new string('部', 25), TaxCategory = "対象外", Amount = 1, PartnerName = new string('取', 301) },
                        Credit = Entry("売上高", 1),
                        Memo = new string('メ', 201),
                    },
                ],
            };
            var errors = YayoiKaikeiJournalWriter.Write([journal]).Errors;
            Assert.That(errors.Select(e => e.ColumnNumber), Is.EquivalentTo(new int?[] { 5, 6, 7, 22, 26 }), string.Join("\n", errors));
            Assert.That(errors.All(e => e.Kind == YayoiFileErrorKind.TooLong), Is.True);
        }

        [Test]
        public void 取引先を設定する科目の補助科目は21文字まで()
        {
            YayoiKaikeiJournal Make(string account, int length) => new()
            {
                Date = new DateOnly(2026, 12, 1),
                Lines = [new() { Debit = Entry(account, 1, sub: new string('補', length)), Credit = Entry("売上高", 1) }],
            };
            Assert.That(YayoiKaikeiJournalWriter.Write([Make("売掛金", 21)]).IsAccepted, Is.True);
            var error = YayoiKaikeiJournalWriter.Write([Make("売掛金", 22)]).Errors.Single();
            Assert.That(error.Kind, Is.EqualTo(YayoiFileErrorKind.TooLong));
            Assert.That(error.ColumnNumber, Is.EqualTo(6));
            //ほかの科目は 24 文字まで
            Assert.That(YayoiKaikeiJournalWriter.Write([Make("普通預金", 24)]).IsAccepted, Is.True);
        }

        [Test]
        public void 金額の範囲()
        {
            Assert.That(YayoiKaikeiJournalWriter.Write([Single(999_999_999_999)]).IsAccepted, Is.True);
            Assert.That(YayoiKaikeiJournalWriter.Write([Single(-99_999_999_999)]).IsAccepted, Is.True);
            var errors = YayoiKaikeiJournalWriter.Write([Single(1_000_000_000_000), Single(-100_000_000_000)]).Errors;
            Assert.That(errors.Select(e => (e.Kind, e.SourceIndex, e.ColumnNumber)), Is.EqualTo(new (YayoiFileErrorKind, int?, int?)[]
            {
                (YayoiFileErrorKind.InvalidNumber, 0, 9),
                (YayoiFileErrorKind.InvalidNumber, 0, 15),
                (YayoiFileErrorKind.InvalidNumber, 1, 9),
                (YayoiFileErrorKind.InvalidNumber, 1, 15),
            }), string.Join("\n", errors));
        }

        [Test]
        public void 範囲の外の金額の仕訳は貸借の合計を取らない()
        {
            //範囲の外の金額を足すと long があふれる。例外にせず、金額のエラーだけを返す
            var journal = new YayoiKaikeiJournal
            {
                Date = new DateOnly(2026, 12, 1),
                Lines = [new() { Debit = Entry("売掛金", long.MaxValue) }, new() { Debit = Entry("売掛金", long.MaxValue) }, new() { Credit = Entry("売上高", 1) }],
            };
            var result = YayoiKaikeiJournalWriter.Write([journal]);
            Assert.That(result.IsAccepted, Is.False);
            Assert.That(result.Errors.Select(e => (e.Kind, e.SourceLineIndex, e.ColumnNumber)), Is.EqualTo(new (YayoiFileErrorKind, int?, int?)[]
            {
                (YayoiFileErrorKind.InvalidNumber, 0, 9),
                (YayoiFileErrorKind.InvalidNumber, 1, 9),
            }), string.Join("\n", result.Errors));
        }

        [Test]
        public void 会計期間の外()
        {
            var options = new YayoiKaikeiWriteOptions { PeriodStart = new DateOnly(2026, 4, 1), PeriodEnd = new DateOnly(2027, 3, 31) };
            Assert.That(YayoiKaikeiJournalWriter.Write([Single(date: new DateOnly(2026, 4, 1)), Single(date: new DateOnly(2027, 3, 31))], options).IsAccepted, Is.True);
            var error = YayoiKaikeiJournalWriter.Write([Single(date: new DateOnly(2027, 4, 1))], options).Errors.Single();
            Assert.That(error.Kind, Is.EqualTo(YayoiFileErrorKind.InvalidDate));
            Assert.That(error.ColumnNumber, Is.EqualTo(4));
            Assert.Throws<ArgumentException>(() => YayoiKaikeiJournalWriter.Write([Single()], new YayoiKaikeiWriteOptions { PeriodStart = new DateOnly(2026, 4, 1) }));
        }

        [Test]
        public void 付箋の範囲()
        {
            var journal = new YayoiKaikeiJournal { Date = new DateOnly(2026, 12, 1), Lines = [new() { Debit = Entry("現金", 1), Credit = Entry("売上高", 1), Sticky = 6 }] };
            var error = YayoiKaikeiJournalWriter.Write([journal]).Errors.Single();
            Assert.That(error.Kind, Is.EqualTo(YayoiFileErrorKind.InvalidValue));
            Assert.That(error.ColumnNumber, Is.EqualTo(23));
        }

        [Test]
        public void 表せない文字と改行()
        {
            var errors = YayoiKaikeiJournalWriter.Write([Single(description: "𠮷テスト"), Single(description: "a\r\nb"), Single(description: "テスト〜")]).Errors;
            Assert.That(errors.Select(e => (e.Kind, e.SourceIndex, e.ColumnNumber)), Is.EqualTo(new (YayoiFileErrorKind, int?, int?)[]
            {
                (YayoiFileErrorKind.UnrepresentableCharacter, 0, 17),
                (YayoiFileErrorKind.UnrepresentableCharacter, 1, 17),
                (YayoiFileErrorKind.UnrepresentableCharacter, 2, 17),
            }), string.Join("\n", errors));
            //UTF-8 なら 𠮷 は書ける
            Assert.That(YayoiKaikeiJournalWriter.Write([Single(description: "𠮷テスト")], new YayoiKaikeiWriteOptions { Encoding = YayoiKaikeiEncoding.Utf8 }).IsAccepted, Is.True);
        }

        [Test]
        public void 文字コードの選択()
        {
            var sjis = YayoiKaikeiJournalWriter.Write([Single(description: "髙㈱")]).Files.Single().Content;
            Assert.That(TestFiles.ShiftJis.GetString(sjis), Does.Contain("髙㈱"));
            var utf8 = YayoiKaikeiJournalWriter.Write([Single(description: "髙㈱")], new YayoiKaikeiWriteOptions { Encoding = YayoiKaikeiEncoding.Utf8 }).Files.Single().Content;
            Assert.That(utf8.Take(3), Is.Not.EqualTo(new byte[] { 0xEF, 0xBB, 0xBF }));
            Assert.That(Encoding.UTF8.GetString(utf8), Does.Contain("髙㈱"));
            var bom = YayoiKaikeiJournalWriter.Write([Single(), Single()], new YayoiKaikeiWriteOptions { Encoding = YayoiKaikeiEncoding.Utf8WithBom, MaxLinesPerFile = 1 });
            Assert.That(bom.Files, Has.Count.EqualTo(2));
            Assert.That(bom.Files.All(e => e.Content.Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF })), Is.True, "each file starts with a BOM");
        }

        [Test]
        public void 区切りを含む摘要は引用符で囲む()
        {
            var file = YayoiKaikeiJournalWriter.Write([Single(description: "売上,\"特\"")]).Files.Single();
            Assert.That(TestFiles.ShiftJis.GetString(file.Content), Does.Contain(",\"売上,\"\"特\"\"\","));
            Assert.That(Rows(file)[0][17 - 1], Is.EqualTo("売上,\"特\""));
        }

        [Test]
        public void 行数の上限で仕訳の境目で分ける()
        {
            //3 行の仕訳 × 4。1 ファイル 7 行までなら 2 つずつ (6 行) に分かれる (3 つ目を入れると 9 行)
            var journals = Enumerable.Range(0, 4).Select(_ => Multi()).ToList();
            var result = YayoiKaikeiJournalWriter.Write(journals, new YayoiKaikeiWriteOptions { MaxLinesPerFile = 7 });
            Assert.That(result.IsAccepted, Is.True, string.Join("\n", result.Errors));
            Assert.That(result.Files.Select(e => (e.FirstJournalIndex, e.JournalCount, e.LineCount)), Is.EqualTo(new[] { (0, 2, 6), (2, 2, 6) }));
            foreach (var file in result.Files)
            {
                var rows = Rows(file);
                Assert.That(rows[0][0], Is.EqualTo("2110"), "a file starts with the first line of a journal");
                Assert.That(rows[^1][0], Is.EqualTo("2101"), "a file ends with the last line of a journal");
                Assert.That(file.DebitTotal, Is.EqualTo(6600));
                Assert.That(file.CreditTotal, Is.EqualTo(6600));
            }
            Assert.That(result.JournalCount, Is.EqualTo(4));
            Assert.That(result.LineCount, Is.EqualTo(12));
            Assert.That(result.DebitTotal, Is.EqualTo(13200));
        }

        [Test]
        public void 公式の上限5000行で分ける()
        {
            //2 行の仕訳 × 2,501 = 5,002 行 → 5,000 行と 2 行
            var journals = Enumerable.Range(0, 2501).Select(i => new YayoiKaikeiJournal
            {
                Date = new DateOnly(2026, 12, 1),
                Lines = [new() { Debit = Entry("現金", i + 1) }, new() { Credit = Entry("売上高", i + 1) }],
            }).ToList();
            var result = YayoiKaikeiJournalWriter.Write(journals);
            Assert.That(result.IsAccepted, Is.True, string.Join("\n", result.Errors));
            Assert.That(result.Files.Select(e => e.LineCount), Is.EqualTo(new[] { 5000, 2 }));
            Assert.That(result.Files[1].FirstJournalIndex, Is.EqualTo(2500));
            Assert.That(Rows(result.Files[0]), Has.Count.EqualTo(5000));
        }

        [Test]
        public void バイト数の上限で分ける()
        {
            var one = YayoiKaikeiJournalWriter.Write([Single()]).Files.Single().Content.Length;
            var result = YayoiKaikeiJournalWriter.Write([Single(), Single(), Single()], new YayoiKaikeiWriteOptions { MaxBytesPerFile = one * 2 });
            Assert.That(result.Files.Select(e => e.JournalCount), Is.EqualTo(new[] { 2, 1 }));
            Assert.That(result.Files[0].Content, Has.Length.EqualTo(one * 2));
            //1 つの仕訳だけで上限を超える
            var error = YayoiKaikeiJournalWriter.Write([Single()], new YayoiKaikeiWriteOptions { MaxBytesPerFile = one - 1 }).Errors.Single();
            Assert.That(error.Kind, Is.EqualTo(YayoiFileErrorKind.TooLarge));
            Assert.That(error.SourceIndex, Is.EqualTo(0));
            //上限は公式の値より大きくできない
            Assert.Throws<ArgumentOutOfRangeException>(() => YayoiKaikeiJournalWriter.Write([Single()], new YayoiKaikeiWriteOptions { MaxLinesPerFile = 5001 }));
            Assert.Throws<ArgumentOutOfRangeException>(() => YayoiKaikeiJournalWriter.Write([Single()], new YayoiKaikeiWriteOptions { MaxBytesPerFile = 500_000_001 }));
        }

        [Test]
        public void ハッシュの安定()
        {
            var a = YayoiKaikeiJournalWriter.Write([Single(), Multi()]).Files.Single();
            var b = YayoiKaikeiJournalWriter.Write([Single(), Multi()]).Files.Single();
            Assert.That(a.Content, Is.EqualTo(b.Content));
            Assert.That(a.ContentHash, Is.EqualTo(b.ContentHash));
            Assert.That(a.ContentHash, Is.EqualTo(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(a.Content)).ToLowerInvariant()));
            Assert.That(YayoiKaikeiJournalWriter.Write([Multi(), Single()]).Files.Single().ContentHash, Is.Not.EqualTo(a.ContentHash));
        }

        [Test]
        public void 仕訳が無ければファイルも無い()
        {
            var result = YayoiKaikeiJournalWriter.Write([]);
            Assert.That(result.IsAccepted, Is.True);
            Assert.That(result.Files, Is.Empty);
        }
    }
}
