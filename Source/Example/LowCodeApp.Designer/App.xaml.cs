using Codeer.LowCode.Blazor.Connectors.Yayoi.Designer;
using Codeer.LowCode.Blazor.Designer;
using Codeer.LowCode.Blazor.Extras.Designer;
using Microsoft.Extensions.DependencyInjection;
using System.Windows;

namespace LowCodeApp.Designer;

public partial class App : DesignerApp
{
    protected override void OnStartup(StartupEventArgs e)
    {
        //DB への接続 (Misoca のデータソースは DbAccessorFactory でコネクターに渡す)
        Services.AddSingleton<IDbAccessorFactory, DbAccessorFactory>();

        //Extras のフィールド (Example/Design のユーザーモジュールのログイン設定・ファイルの置き場)
        ExtrasDesignerInitializer.Initialize(BlazorRuntime);

        //Misoca: AI 用の仕様ドキュメントの登録。base.OnStartup より前に呼ぶ
        MisocaDesignerInitializer.Initialize(DesignerEnvironment);

        base.OnStartup(e);

        //Misoca: 接続文字列の誤りを伝えるデザインチェック。base.OnStartup の後に呼ぶ
        MisocaDesignerInitializer.Setup(DesignerEnvironment);
    }
}
