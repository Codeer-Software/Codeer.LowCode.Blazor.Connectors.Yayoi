# Misoca のモック

`Source/Misoca.Mock` は、Misoca API v3 の口を真似る開発用のサーバー (ASP.NET Core) です。実物の Misoca のアカウントが無くても、コネクターをつないだアプリやデザイナを動かせます。
パッケージにはしません。

**公開の Swagger (https://app.misoca.jp/api/v3/swagger_doc) と v3 の説明 (https://doc.misoca.jp/v3/) の読みで作ったもので、実物の応答を写したものではありません。**
モックで動いても、実物で同じに動くとは限りません (資料から決まらない所は CLAUDE.md の「未確認」)。

## 1. 起動

```bash
cd Source
dotnet run --project Misoca.Mock
```

既定で `http://localhost:5094` で待ち受けます。起動すると、接続文字列の例・アプリケーションの ID とシークレット・表ごとの行の数が出ます。

| 引数 | 内容 |
|---|---|
| `--urls http://localhost:5095` | 待ち受ける URL を変える |
| `--data <ファイル>` | 読み込むデータのファイルを変える (既定は `mock-data.json`) |

`dotnet run` に渡すときは `--` の後に書きます (`dotnet run --project Misoca.Mock -- --urls http://localhost:5095`)。
データはメモリにだけ持ちます。作成した行は止めると消え、`mock-data.json` は書き換えません。

## 2. アプリ・デザイナからつなぐ

データソースの接続文字列の `BaseUrl` をモックにします (http はループバックのときだけ使えます)。

```text
Provider=Misoca;BaseUrl=http://localhost:5094;AccessToken=mock-access-token
```

| トークン | できること |
|---|---|
| `mock-access-token` | 読み書き (write) |
| `mock-read-token` | 読むだけ (read)。作成・状態の操作をすると 403 |

トークンのファイルを使う形 (`ClientId`・`ClientSecret`・`TokenFile`) を試すときは、アプリケーションの ID `mock-client-id`、シークレット `mock-client-secret` を使います。
モックの `/oauth2/authorize` は同意の画面を出さず、すぐに `redirect_uri` へ `code` と `state` を付けて戻します。`/oauth2/token` は認可コードとリフレッシュトークンの交換を受け付けます。

## 3. データ

`mock-data.json` は架空のデータです (会社名・人名・住所・番号・トークンはすべて作り物)。中身は次のとおりです。

- 利用者 (`user`。ID 10001)・アプリケーション (`clients`)・トークン (`access_tokens`・`refresh_tokens`)・自社の情報 (`company`)
- 6 つの表 (`contact_groups`・`contacts`・`dealing_items`・`invoices`・`estimates`・`delivery_slips`)。非表示の取引先・送り先、ごみ箱・処理済の書類、明細の無い請求書も入っています

ほかのデータで試したいときは、このファイルを写して書き換え、`--data` で渡します。足りない項目 (作成日時・取引先名など) はモックが埋めます。

## 4. 状態の操作

`PUT` / `DELETE` の `/api/v3/{invoice|contact_group|contact}/{id}/{操作}` を受け付けます (Swagger にある操作だけ)。

| 操作 | 対象 | PUT | DELETE |
|---|---|---|---|
| `trashed` | 請求書・取引先・送り先 | ごみ箱へ移す / 非表示にする | 戻す |
| `submitted` | 請求書 | 請求済にする | 未請求に戻す |
| `paid` | 請求書 | 入金済にする (本文の `paid_on` が入金日) | 未入金に戻す |

- 操作のたびに `lock_version` を 1 進め、`updated_at` を今の時刻にします
- 次の 2 つは資料から決まらないので、**モックが決めたもの**です (実物で同じとは限りません): `paid` の PUT は本文が必須で、無ければ 400 (Swagger の body は required)。本文に `paid_on` が無いとき (`{}`) はお支払い期限 (`payment_due_on`) を入金日にし、それも無ければ 422 (「入金日を入力してください」)。ごみ箱の (非表示の) 行への `trashed` 以外の操作は 404

## 5. 挙動の切り替え (テストから)

資料から決まらない挙動は `MockMisocaBehavior` (`MockMisoca.Behavior`) で切り替えます。コマンドの引数ではなく、テストのコードから設定します。

| 項目 | 既定 | 内容 |
|---|---|---|
| `RotateRefreshToken` | true | トークンの更新でリフレッシュトークンを新しくするか |
| `AccessTokenLifetimeSeconds` | 86400 | アクセストークンの有効期間。0 なら応答に `expires_in` を入れない |
| `MaxPerPage` / `DefaultPerPage` | 100 / 25 | 一覧の 1 ページの行の数の上限と既定 |
| `PaginateContacts` | false | 取引先・送り先の一覧もページに分けるか |
| `GetByIdReturnsHidden` | true | ID の 1 件の読み出しで、ごみ箱・非表示の行を返すか |
| `ListIncludesItems` | true | 書類の一覧の要素に明細 (`items`) を入れるか。false なら一覧から `items` を外す (ID の 1 件の読み出しには入る) |
| `NextLinkKeepsQuery` | true | 一覧の `Link` の URL (`rel="next"`・`"last"`) に要求のクエリ (`type`・`per_page` など) を引き継ぐか。false なら `page` だけにする |

テストは、決まらない挙動の両側でコネクターの結果が同じになることを確かめています。モックの既定の挙動に頼ったコードは書かないでください。

ほかに、テストの道具として次のものがあります。

- `EnqueueFault`: 次の要求に障害を起こす (ステータス・`Retry-After`・応答の前の切断・処理した後の切断。メソッド (GET / POST / PUT / DELETE) とパスで対象を絞れる)
- `Requests` / `ClearRequests`: 受けた要求の記録
- `Rows` / `Row` / `AddRow` / `SetValue`: 表の行を見る・足す・書き換える
- `IssueCode` / `AddAccessToken` / `AddRefreshToken` / `RevokeAccessTokens`: 認可コードとトークンの用意・失効
- `Now`: モックの時刻の差し替え

テストでは、同じ口を `TestServer` で立てます (`Source/Codeer.LowCode.Blazor.Connectors.Yayoi.Test/Harness/MockHarness.cs`)。
