# サンプルアプリ (Source/Example) を手元で動かす

`Source/Example` は、コネクターとファイル連携のライブラリを組み込んだ Web アプリ (Cookie 認証のテンプレート) とデザイナ、そのデザインのプロジェクトです。
Misoca のモックにつないで、請求書 (明細つき) の一覧・検索・作成・請求済 / 入金済への変更・ごみ箱・PDF、取引先と送り先、
弥生販売のファイルの取込 (検査つき) と、弥生販売の受注の取込ファイル・弥生会計 Next の仕訳のファイルの作成を試せます。
**Misoca の実物・弥生販売・弥生会計 Next の実物では確かめていません** (モックと作り物のファイルだけ)。

| フォルダ | 内容 |
|---|---|
| `LowCodeApp.Server` / `LowCodeApp.Client` / `LowCodeApp.Client.Shared` | Web アプリ。Misoca のコネクターの組み込みは `LowCodeApp.Server/Infrastructure/DataService.cs` (`DbAccess`)。Misoca の認可と PDF の口は `Controllers/MisocaController.cs`、弥生のファイルの口は `Controllers/YayoiFilesController.cs` と `Yayoi/` |
| `LowCodeApp.Designer` | コネクターを組み込んだデザイナ |
| `Design` | デザインのプロジェクト (`app.clprj`)。モジュールは下の表 |
| `Data/main.sql` | SQLite の表 (ログインするユーザー・取込と出力の記録・取り込んだ行・受注・仕訳の対応) と、最初のデータ (ユーザー 2 人・受注 1 件・仕訳の対応 1 件) |

.NET 10 の SDK が要ります (デザイナとモックは .NET 8)。Elaphos のライセンスを登録したマシンで動かします。
以下のパスは例です。変えるときは、それぞれの設定を同じ値にそろえます。

## 1. モックを起動する

```
dotnet run --project Source/Misoca.Mock
```

`http://localhost:5094` で待ち受けます。データは `Source/Misoca.Mock/mock-data.json` (架空の取引先・送り先・品目・請求書 5 件 (1 件はごみ箱)・見積書・納品書) で、モックを止めると最初に戻ります。モックの使い方は [MisocaMock.md](MisocaMock.md) にあります。

## 2. デザイナの設定を作る

`Source/Example/Design/designer.settings.Development.json` を作ります (`.gitignore` に入っているので、リポジトリには入りません)。

```json
{
  "ConnectionStrings": {
    "Main": "Data Source=C:/Codeer.LowCode.Blazor.Local/Data/yayoi_example.db;",
    "Misoca": "Provider=Misoca;BaseUrl=http://localhost:5094;AccessToken=mock-access-token"
  },
  "CurrentDeployInfoName": "local",
  "DeployInfo": {
    "local": {
      "DeployMethod": "FileSystem",
      "AppName": "App",
      "Directory": "C:\\Codeer.LowCode.Blazor.Local\\Designs\\Yayoi"
    }
  }
}
```

- デザイナは表と列を Misoca に問い合わせません (表と列は固定の定義)。デザイナの Misoca の接続文字列は、誤りがデザインチェックに出るかを見るためだけに使います
- コマンドで送る (下の 4.) ときは、`local` に `"AllowCliDeploy": true` も書きます

## 3. DB を作る

`C:\Codeer.LowCode.Blazor.Local\Data` のフォルダを作ってから、デザイナをビルドして (WPF なので VS の MSBuild)、`sql` コマンドで `Data/main.sql` を流します。

```
LowCodeApp.Designer.exe sql Source/Example/Design --datasource Main --file Source/Example/Data/main.sql --out sql-result.json
```

## 4. デザインを送る

デザイナで `Source/Example/Design/app.clprj` を開き、デプロイします。`C:\Codeer.LowCode.Blazor.Local\Designs\Yayoi\App.zip` ができます。
コマンドなら `LowCodeApp.Designer.exe deploy Source/Example/Design --out deploy-result.json` です (設定に `AllowCliDeploy` が要ります)。

## 5. アプリを起動して Misoca を認可する

Misoca の接続文字列は `appsettings` に書かず、環境変数で渡します (PowerShell の例)。Web アプリは、トークンを更新する使い方 (`ClientId`・`ClientSecret`・`TokenFile`) にします。

```
$env:ConnectionStrings__Misoca = "Provider=Misoca;BaseUrl=http://localhost:5094;ClientId=mock-client-id;ClientSecret=mock-client-secret;TokenFile=C:\Codeer.LowCode.Blazor.Local\Data\misoca-token.json"
dotnet run --project Source/Example/LowCodeApp.Server --launch-profile http
```

`http://localhost:5095` を開き、admin / admin でログインします。最初に、ホームの「Misoca の認可」を開きます (新しいタブ)。
モックは同意の画面を出さずに戻り先へ返すので、「Misoca の認可が済みました」と出て `TokenFile` のファイルができます。これで Misoca の画面が使えます (認可の前は「Misoca の認可が切れています」のエラーになります)。

- 認可の口 (`/api/yayoi/misoca/authorize` → Misoca → `/api/yayoi/misoca/callback`) は、役割が「管理者」のユーザーだけが使えます。確認用の値 (state) は Cookie に入れて戻り先で確かめます
- 戻り先の URL は `appsettings.json` の `MisocaAuthorization:RedirectUri` に書けます (空なら要求の URL から作ります。実物の Misoca につなぐときは、Misoca のアプリケーションに登録した URL を書きます)。`Scope` は `Read` か `Write`
- アクセストークンを直接渡す使い方 (`AccessToken=...`) もできますが、その場合は認可の口は使えません

### ユーザー

| ユーザー | 役割 | できること |
|---|---|---|
| admin / admin | 管理者 | すべて (Misoca の書類・取引先・品目の読み書き、認可) |
| sales / sales | 営業 | 弥生のファイルの取込・作成と受注。Misoca の書類 (請求書・見積書・納品書と請求書の明細) は読めません (一覧が空・PDF は 404)。取引先・送り先・品目は読めます |

ユーザーのパスワードは `Data/main.sql` の見本の値です。手元以外で動かすときは変えてください。

## モジュール

Misoca (データソース `Misoca`):

| モジュール (メニュー) | 内容 |
|---|---|
| `Invoice` (請求書) | 一覧 (請求日の新しい順・3 件ずつ)・請求書番号 / 件名 / 請求 / 入金で検索・見出しで並べ替え。作成は明細つき (明細は親の `items` 列。行は `DocumentItem`)。作成の後は請求・入金の状態と入金日だけ変えられ、ほかは表示だけ (Misoca の公開の API に書類の更新が無いため)。「ごみ箱へ移す」と一覧の削除はごみ箱 (Misoca の画面から戻せます)。「PDF を開く」。楽観ロック (`lock_version`) |
| `Estimate` (見積書)・`DeliverySlip` (納品書) | 一覧・作成 (明細つき)・PDF。作成の後は表示だけ (更新・削除の API が無い) |
| `InvoiceLine` (請求書の明細) | 明細の表 `invoice_items` (読み取り専用)。請求書をまたいで明細を検索します |
| `ContactGroup` (取引先)・`Contact` (送り先) | 一覧・作成・詳細。取引先の詳細に送り先の一覧、送り先の詳細に取引先へのリンク。非表示の取引先・送り先は出ません。削除はできません (このデザインでは閉じてあります) |
| `DealingItem` (品目) | 一覧・作成 |
| `DocumentItem` | 書類の明細の行 (JSON のノードを列にしたもの)。メニューには出しません |

Misoca の書類 (請求書・見積書・納品書・請求書の明細) は、役割が「管理者」のユーザーだけが読み書きできます (モジュールの `UserReadCondition` / `UserWriteCondition`)。

弥生販売・弥生会計 Next (データソース `Main` = SQLite。ファイルの読み書きはホストの `Yayoi/YayoiFileService.cs` が `ModuleDataIO` で保存します):

| モジュール (メニュー) | 内容 |
|---|---|
| `HanbaiImport` (弥生販売の取込) | 種類 (得意先台帳・商品台帳・受注明細・売上明細) とファイルを選んで「取込」。保存してから検査し、通れば行を下の表に入れて状態を「取込済」にします。誤りがあれば何も入れずに状態を「エラー」にし、「結果」に行・列・理由を出します。同じ内容 (ハッシュ) のファイルを同じ種類で取り込み済みなら断ります (同時に「取込」を押しても、二度目は保存で落ちます: 同じレコードは楽観ロック、別のレコードは表の一意インデックス)。保存の失敗の原文 (DB の例外) は開発時だけ出し、本番は固定の文言とリクエストの Id (原文はサーバーのログ) |
| `HanbaiCustomer` (得意先)・`HanbaiProduct` (商品)・`HanbaiSlipLine` (受注・売上の明細) | 取り込んだ行 (表示だけ)。どの取込で入ったかのリンクつき |
| `SalesOrder` (受注 (弥生販売へ出力))・`SalesOrderLine` | 弥生販売へ渡す受注 (アプリで入力する)。見本に伝票番号 101 の受注 (明細 2 行) が入っています |
| `KaikeiMapping` (仕訳の対応) | 弥生販売の課税区分 → 弥生会計 Next の借方 / 貸方の勘定科目と税区分。見本に課税区分 13 の対応が入っています (科目名は作り物。事業所に登録されている名前を書きます) |
| `FileExport` (弥生へ渡すファイル) | 種類 (受注取込ファイル・仕訳) と期間を入れて「作成」。保存してからファイルを作って検査し、通れば状態を「作成済」にして件数・合計・ハッシュを記録し、ダウンロードのリンクを出します。誤りがあれば作らずに、どの伝票・行かと理由を「結果」に出します |
| `AppUser` (ユーザー) | ログインするユーザーと役割 |

- 受注取込ファイルは、期間の伝票日付の受注 (`SalesOrder`) を弥生販売 27 の受注伝票の形で書きます (取引区分・税転嫁・端数処理・明細区分は見本の値で固定)
- 仕訳は、期間の取り込み済みの売上明細を伝票ごと・課税区分ごとに 1 行の仕訳にします。伝票は取込と伝票の通し番号 (取り込んだファイルの中の伝票の順。`HanbaiSlipLine` の `SlipSeq`) で分けます (売上は同じ伝票番号の別の伝票があり得るため)。対応の無い課税区分・伝票の境目が決まらなかった取込の売上があれば、その売上の伝票と行を出して止めます (一部だけの仕訳は作りません)
- ダウンロードは、そのときのデータでファイルを作り直し、作成のときのハッシュと同じときだけ返します (違えば「作り直してください」と出します)。弥生側で取り込んだかどうかはアプリでは分かりません

DB とデザインの置き場所は `LowCodeApp.Server/appsettings.Development.json` (`ConnectionStrings:Main`・`DesignFileDirectory`) です。環境変数 `ConnectionStrings__Main`・`DesignFileDirectory` でも上書きできます。

## テンプレートとの違い

Example は Starter の Cookie のテンプレートを書き出したもの (`StarterTool export-app`) に、次を足しています。それ以外のファイルはテンプレートのままです。

| ファイル | 違い |
|---|---|
| `LowCodeApp.Server/LowCodeApp.Server.csproj` | コネクター (`Codeer.LowCode.Blazor.Connectors.Yayoi.Server`) のプロジェクトの参照 |
| `LowCodeApp.Server/Infrastructure/DataService.cs` | `DbAccess` にコネクターを渡す (`MisocaConnection.FromDataSources` → `MisocaConnector`) |
| `LowCodeApp.Server/Infrastructure/ExceptionHandlerUtils.cs` | Misoca の失敗 (`MisocaException`) を種類ごとの日本語の文言にする・失敗した保存で Misoca に書き込み済みの行 (`UnrevertedRecords`) を文言に足す |
| `LowCodeApp.Server/Controllers/MisocaController.cs` | 書類の PDF (本体の読み出しで読めることを確かめてから返す) と、最初の認可 (管理者だけ・state の確かめ) |
| `LowCodeApp.Server/Controllers/YayoiFilesController.cs`・`Yayoi/` | 弥生販売のファイルの取込、受注取込ファイルと仕訳のファイルの作成とダウンロード |
| `LowCodeApp.Server/appsettings.json`・`appsettings.Development.json` | データソース `Misoca` (`Connector`)・`MisocaAuthorization`・SQLite の置き場所・デザインの置き場所 |
| `LowCodeApp.Server/Properties/launchSettings.json` | ポート (http 5095 / https 7139) |
| `LowCodeApp.Designer/*` | コネクターを組み込んだデザイナ (`App.xaml.cs` で `MisocaDesignerInitializer.Initialize` / `Setup`、`DbAccessorFactory` で `CreateConnectors`)。テンプレートのデザイナにある `App.config`・`Resources` は持っていません (ほかのコネクターの Example と同じ形) |

## テスト

ブラウザのテスト `Source/Codeer.LowCode.Blazor.Connectors.Yayoi.SeleniumTest` は、ここまでの手順を一時フォルダで自動で行い (モック (テストのプロセスの中)・DB・App.zip・アプリの起動・管理者での Misoca の認可)、ヘッドレスの Chrome で操作します。
上の手順で作った設定や DB は使いません。Chrome と、Elaphos のライセンスを登録したマシンが要ります。

```
cd Source
MSBUILDDISABLENODEREUSE=1 dotnet build Codeer.LowCode.Blazor.Connectors.Yayoi.SeleniumTest -m:1
dotnet test Codeer.LowCode.Blazor.Connectors.Yayoi.SeleniumTest --no-build
```

デザイナのテスト `Source/Codeer.LowCode.Blazor.Connectors.Yayoi.DesignerTest` は、Example のデザイナを起動して Friendly で操作します (WPF なので VS の MSBuild でビルドする)。Misoca には送りません。
