# Misoca

Misoca (弥生の請求書のサービス) の取引先・送り先・品目・請求書・見積書・納品書 (と、3 つの書類の明細) を、Elaphos のモジュールのデータソースにします。
モジュールの作り方は DB のテーブルと同じで、一覧・検索・詳細・作成と、請求書の状態の更新・ごみ箱へ移す削除が Misoca API v3 の読み書きになります。

> 0.1.0 は、実物の Misoca での確認がまだ済んでいません。公開の資料 (Swagger と v3 の説明) から作ったモックを相手にした自動テストまでです。
> 使う前に、検証用のアカウントで読み出しと作成・状態の更新・削除を確かめてください ([TODO.md](TODO.md) の 1。実物を相手にしたテストの流し方は [TestEnvironment.md](TestEnvironment.md))。

## 1. 準備

- Misoca のアカウント (検証には、業務のデータの無い検証用のものを使います)
- Misoca の「アプリケーション登録」(https://app.misoca.jp/oauth2/applications) で作ったアプリケーションの ID とシークレット。コールバック URL はアプリ (ホスト) の認可の戻り先の URL にします
- アプリ (サーバー) に `Codeer.LowCode.Blazor.Connectors.Yayoi.Server`、デザイナに `Codeer.LowCode.Blazor.Connectors.Yayoi.Designer`

## 2. 設定

データソースの `DataSourceType` は `Connector`、`ConnectionString` は `Provider=Misoca;` で始めます。

```json
{
  "Name": "Misoca",
  "DataSourceType": "Connector",
  "ConnectionString": "Provider=Misoca;ClientId=<アプリケーションの ID>;ClientSecret=<シークレット>;TokenFile=C:\\AppData\\misoca-token.json;ExpectedUserId=12345"
}
```

| 項目 | 内容 |
|---|---|
| `ClientId`・`ClientSecret`・`TokenFile` | アプリケーションの ID とシークレット、トークンを置くファイル (絶対パス)。トークンは期限の前と、Misoca が 401 を返したときに更新して、ファイルに書き戻します |
| `AccessToken` | 更新しないトークンを直接書くとき。`ClientId`・`ClientSecret`・`TokenFile` とはどちらか一方です |
| `ExpectedUserId` | 任意。最初に Misoca の利用者の ID を確かめ、違えば何も送らずにエラーにします (検証用と本番のアカウントの取り違えを防ぐ)。トークンのファイルが別のトークンに替わったとき (認可のやり直し・手での差し替え) も確かめ直します。`ExchangeCodeAsync` も、違うアカウントのトークンはファイルに書きません |
| `MaxRows` | 1 回の読み出しで受け取る行の上限 (既定 5000)。超えたらエラーにします (切り捨てません) |
| `TimeoutSeconds` | 1 回の要求の待ち時間 (既定 100) |
| `BaseUrl` | 既定 `https://app.misoca.jp`。開発用のモックにつなぐときだけ変えます ([MisocaMock.md](MisocaMock.md)) |

接続文字列にはシークレットが入るので、appsettings に書かずに環境変数 (`ConnectionStrings__<名前>` など) やユーザー シークレットに置いてください。
誤った設定は、既定の値で動かずにエラーにします (エラーの文言にシークレットや値は入りません)。

アプリとデザイナの `DbAccessor` の `Connectors` にコネクターを渡します。

```csharp
//アプリ (サーバー)
var dbAccess = new DbAccessor(dataSources)
{
    Connectors = MisocaConnection.FromDataSources(dataSources).Select(e => new MisocaConnector(e)).ToArray(),
};

//デザイナ (App.xaml.cs で MisocaDesignerInitializer.Initialize を base.OnStartup の前に、Setup を後に呼ぶ)
var dbAccess = new DbAccessor(dataSources) { Connectors = MisocaDesignerInitializer.CreateConnectors(dataSources) };
```

表と列は決まっているので、デザイナが Misoca に問い合わせることはありません (メタ情報のファイルや更新のメニューもありません)。

## 3. 最初の認可 (トークンのファイルを作る)

`TokenFile` を使うときは、最初に 1 回、Misoca のアカウントの持ち主が認可してトークンのファイルを作ります。画面と受け口 (Controller) はアプリ (ホスト) が作り、`MisocaAuthorization` を使います。

1. `MisocaAuthorization.CreateState()` で state を作ってセッションなどに取っておき、`CreateAuthorizationUrl(redirectUri, state, MisocaScope.Write)` の URL へ利用者を送ります (読むだけなら `MisocaScope.Read`。作成・更新・削除には `Write` が要ります)
2. Misoca が `redirectUri` に `code` と `state` を付けて戻します。`state` が 1 で取っておいたものと同じことを確かめます
3. `ExchangeCodeAsync(code, redirectUri)` でトークンに換えると、`TokenFile` に書かれます

誰に認可の操作をさせるか (管理者だけにするなど) は、アプリが決めます。認可コードは 1 回しか使えません。
トークンが受け付けられなくなったら (`MisocaException` の `Kind` が `Authentication`)、もう一度認可してください。

## 4. 表と列

| 表 (`DbTable`) | 内容 |
|---|---|
| `contact_groups` | 取引先 |
| `contacts` | 送り先 (取引先の下の宛先。`contact_group_id` で取引先を指す) |
| `dealing_items` | 品目 |
| `invoices` | 請求書 |
| `estimates` | 見積書 |
| `delivery_slips` | 納品書 |
| `invoice_items`・`estimate_items`・`delivery_slip_items` | 請求書・見積書・納品書の明細 (読むだけ。1 行が明細 1 行) |

- 列名は Misoca の API の項目名のままです。入れ子の項目は `body_notes` のように `親_項目` にしてあります
- Id フィールドの `DbColumn` は、どの表も `id` です。Id は Misoca が採番します
- 書類の `contact_id` は送り先の `id` を指します
- 書類の明細は、親の行の `items` 列に入っています。**書くのは親の `items` 列** (DB の JSON の列の一覧と同じく、ListField と JsonField)、**読む・検索するのは明細の表**です
- 明細の表の列は、`id` (「親の ID:順番」の文字。例 `5002:1`)・親の ID (`invoice_id` など)・`line_number` (1 から)・明細の項目です。親の ID か `id` を「一致」「値のどれか」で絞ると、その親だけを読みます。それ以外の条件では親の表を全部読んで明細を開きます
- 明細の表の `MaxRows` は、親の行の数と、開いた明細の行の数の両方に効きます
- Misoca の一覧の応答に明細が入っていないとき (実物では未確認) は、親を 1 件ずつ読み直して明細を取ります。そのときは親の行の数だけ要求が増えます (親が 100 件なら一覧の要求に加えて 100 回)
- 日時の列は UTC の時点として渡します (フィールドの `SaveAsUtc` を有効にします)

全部の列の一覧と、モジュールの作り方の決まりは、デザイナの AI 用の仕様 (`Source/Codeer.LowCode.Blazor.Connectors.Yayoi.Designer/SpecDocs/Misoca.md`) にあります。

## 5. できること・できないこと

| 表 | 作成 | 更新 | 削除 |
|---|---|---|---|
| `contact_groups`・`contacts` | ○ | × | 非表示にする |
| `dealing_items` | ○ | × | × |
| `invoices` | ○ | 状態の列だけ (下) | ごみ箱へ移す |
| `estimates`・`delivery_slips` | ○ | × | × |
| 明細の表 | × | × | × (親の `items` 列で書く) |

- Misoca の公開の API には、汎用の更新・削除がありません。更新は状態を変える API に、削除はごみ箱へ移す / 非表示にする API に結んであります。× の操作はエラーです (モジュールの `CanUpdate`・`CanDelete` を false にします)
- 書類の PDF は `MisocaConnection` の `GetInvoicePdfAsync` / `GetEstimatePdfAsync` / `GetDeliverySlipPdfAsync` で取れます。この呼び出しは権限を確かめないので、アプリが本体の読み出しでその行を読めることを確かめてから呼び、PDF を返す口もアプリが作ります
- 郵送・メールの送信・処理済にする操作はできません。Misoca の画面で行います
- ごみ箱の書類・非表示の取引先と送り先は読めません (一覧にも、ID を指定しても出ません)。戻すのも Misoca の画面です。処理済の書類は読めます (`archived_at` で分かります)
- 添付ファイル (FileField・ImageField)・QueryField・ExecuteSqlField は使えません

### 請求書の状態の更新

| 列 | 値 | 意味 |
|---|---|---|
| `invoice_status` | 1 / 0 | 請求済にする / 未請求に戻す |
| `payment_status` | 1 / 0 | 入金済にする / 未入金に戻す |
| `invoice_payment_history_last_paid_on` | 日付 | 入金日。`payment_status` を 1 にするときだけ添えられます。更新の値にあればその値 (今と同じ値でも送ります)、無ければ読んだ行の値を送ります。どちらも空なら入金日を送らず (本文は空の `{}`)、Misoca の既定に任せます (既定が何かは実物では未確認) |

- 更新で書けるのは上の列だけです。ほかの列の値を変えて保存すると、何も送らずにエラーになります (文言に列の名前が出ます)。値の変わっていない列は送りません
- **外への影響**: 請求済にすると、Misoca の側で弥生会計 Next への自動送信を設定している事業者では、請求書が会計の明細として弥生会計 Next に送られます (Misoca の画面で請求済にしたときと同じ)。請求済にする画面には、そのことを利用者に伝える文を添えてください
- 請求済と入金済を一度に変えると、Misoca には 2 回に分けて書きます。2 回目が失敗すると 1 回目は書かれたまま残り、エラーの文言にどこまで書いたかが出ます。送り直しはしません
- 書く前に行を読み、楽観ロックの版と、本体が渡す行の条件 (権限など) を確かめます。Misoca に版つきの更新が無いので、確かめてから書くまでの間に別の更新があっても防げません
- 楽観ロックを使うなら OptimisticLockingField (`DbColumn` は `lock_version`・`IncrementVersion` は false) を置きます。版は Misoca が進めます
- 0 / 1 と Misoca の「未 / 済」の対応は、公開の資料からの読みです (実物では未確認)

### 削除

- 請求書はごみ箱へ移し、取引先・送り先は非表示にします。どちらも読み出しに出なくなります
- 既にごみ箱にある (非表示の) 行・無い行の削除は何もしません

## 6. 制限

- Misoca に任せる絞り込みは **ID の指定 (20 個まで) だけ**です。それ以外の条件・並び・ページ・件数・集計は、表の行を全部読んでからアプリの側で処理します。行の多い表では遅くなり、`MaxRows` を超えるとエラーになります
- 文字の一致は大文字・小文字を区別します (部分一致は区別しません)
- Misoca への書き込みは DB のトランザクションに入りません。1 行ずつ確定し、後の行で失敗しても先に書いた行は戻りません (本体が保存の結果の `UnrevertedRecords` に載せます)
- 書き込みは送り直しません。送った後に結果を受け取れなかったときは `WriteResultUnknown` で、Misoca に作られたかどうかは分かりません。Misoca の画面で確かめてから、もう一度作るか決めてください
- 読み出しは、混んでいる・一時的な障害のときに 4 回まで送り直します
- 作成で値を入れなかった項目は Misoca の既定になります。合計と消費税は Misoca が計算します

## 7. エラー

失敗は `MisocaException` で、`Kind` で種類が分かります。

| `Kind` | 内容 |
|---|---|
| `NotSupported` | 設定の誤り・このコネクターでできない操作 (状態の列のない表の更新・削除の操作の無い表の削除・明細の表への書き込みなど) |
| `Authentication` | トークンが受け付けられない。再認可が要ることがあります |
| `UserMismatch` | 認可した利用者が `ExpectedUserId` と違う (何も送っていません) |
| `Forbidden` | 権限が無い (読むだけの認可で作成したなど) |
| `NotFound` | 対象が無い |
| `InvalidRequest` | 要求の誤り (更新で書けない列を変えた・状態の値が 0 / 1 でないなど)・Misoca の検証のエラー (Misoca の理由を文言に入れます) |
| `Conflict` | ほかの更新と衝突した |
| `ServiceUnavailable` | Misoca 側・通信の障害 (書き込みでは、送っていないと分かっているとき) |
| `WriteResultUnknown` | 書き込みの結果が分からない |
| `Unknown` | 上のどれにも当たらない応答 |

文言は英語で、トークン・シークレット・ホスト名は入りません。利用者向けの文言はアプリが `Kind` から作ってください。
