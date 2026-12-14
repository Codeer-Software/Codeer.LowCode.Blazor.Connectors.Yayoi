using Codeer.LowCode.Blazor.Connectors.Yayoi.Designer;
using Codeer.LowCode.Blazor.DataIO.Db;
using Codeer.LowCode.Blazor.DbAccess;
using Codeer.LowCode.Blazor.Designer;
using Codeer.LowCode.Blazor.SystemSettings;

namespace LowCodeApp.Designer
{
    public class DbAccessorFactory : IDbAccessorFactory
    {
        //Misoca のデータソースはコネクターが、それ以外は DbAccessor が受け持つ (表と列は決まっているので、デザイナは Misoca に問い合わせない)
        public IDbAccessor Create(DataSource[] dataSources)
            => new DbAccessor(dataSources) { Connectors = MisocaDesignerInitializer.CreateConnectors(dataSources) };
    }
}
