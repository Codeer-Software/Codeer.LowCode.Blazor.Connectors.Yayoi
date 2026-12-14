using Codeer.LowCode.Blazor;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Match;

namespace LowCodeApp.Server.Yayoi
{
    /// <summary>
    /// Example の Controller がモジュールの行を読み書きするための小さな道具。読み書きはどれも本体の ModuleDataIO を通す
    /// (ログインしているユーザーの権限で読み書きする。SQL は書かない)。
    /// </summary>
    static class ModuleRows
    {
        /// <summary>Id で 1 行を読む。無い・読めないときは null (権限で読めないモジュールの例外も null にする)。</summary>
        public static async Task<ModuleData?> FindAsync(ModuleDataIO io, string moduleName, string? id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            try
            {
                var condition = new SearchCondition
                {
                    ModuleName = moduleName,
                    Condition = new FieldValueMatchCondition { SearchTargetVariable = "Id.Value", Value = new StringValue { Value = id } },
                };
                return (await io.GetListAsync(condition, 0)).Items.FirstOrDefault();
            }
            catch (LowCodeAccessDeniedException)
            {
                return null;
            }
        }

        /// <summary>条件に合う行を全部読む (ページを順に読む)。</summary>
        public static async Task<List<ModuleData>> ReadAllAsync(ModuleDataIO io, SearchCondition condition)
        {
            var list = new List<ModuleData>();
            for (var page = 0; ; page++)
            {
                var result = await io.GetListAsync(condition, page);
                list.AddRange(result.Items);
                if (result.Items.Count == 0 || condition.LimitCount == null || list.Count >= result.TotalCount) return list;
            }
        }

        public static string Text(ModuleData data, string field)
            => data.Fields.TryGetValue(field, out var value) ? value switch
            {
                TextFieldData e => e.Value ?? string.Empty,
                SelectFieldData e => e.Value ?? string.Empty,
                LinkFieldData e => e.Value ?? string.Empty,
                IdFieldData e => e.Value ?? string.Empty,
                _ => string.Empty,
            } : string.Empty;

        public static decimal? Number(ModuleData data, string field)
            => data.Fields.TryGetValue(field, out var value) && value is NumberFieldData number ? number.Value : null;

        public static DateOnly? Date(ModuleData data, string field)
            => data.Fields.TryGetValue(field, out var value) && value is DateFieldData date ? date.Value : null;

        public static TextFieldData TextValue(string? value) => new() { Value = value };
        public static SelectFieldData SelectValue(string? value) => new() { Value = value };
        public static LinkFieldData LinkValue(string? value) => new() { Value = value };
        public static NumberFieldData NumberValue(decimal? value) => new() { Value = value };
        public static DateFieldData DateValue(DateOnly? value) => new() { Value = value };
        public static DateTimeFieldData DateTimeValue(DateTime? value) => new() { Value = value };

        /// <summary>新しい行の保存 (Id は DB が採番する)。</summary>
        public static ModuleSubmitData Add(string moduleName, Dictionary<string, FieldDataBase> fields)
        {
            var data = new ModuleData { Name = moduleName, Fields = fields };
            var submit = new ModuleSubmitData { ModuleName = moduleName };
            submit.Add.Add(data);
            return submit;
        }

        /// <summary>読んだ行の一部の項目の更新 (載せた項目だけが書かれる)。</summary>
        public static ModuleSubmitData Update(ModuleData row, Dictionary<string, FieldDataBase> fields)
        {
            var data = row.CreateUpdateData();
            foreach (var (name, value) in fields) data.Fields[name] = value;
            var submit = new ModuleSubmitData { ModuleName = row.Name, Id = Text(row, "Id") };
            submit.Update.Add(data);
            return submit;
        }
    }
}
