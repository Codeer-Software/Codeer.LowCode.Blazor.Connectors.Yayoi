# Misoca ｜ 請求書・送り先・PDFのREST API調査

2026-12-11。公開Swagger 2.0を取得し、実際のパス・HTTPメソッド・必須項目・レスポンス定義を確認した。Misocaは弥生のクラウド請求書製品。このAPIの認証で、弥生販売の受注伝票や弥生会計 Nextの仕訳を直接操作することは設計の前提にしない。[API総合](https://doc.misoca.jp/) ／ [v3共通仕様](https://doc.misoca.jp/v3/) ／ [公式Swagger JSON](https://app.misoca.jp/api/v3/swagger_doc)

## 接続契約

基底 `https://app.misoca.jp/api/v3`。OAuth 2.0認可コード方式。アプリ登録は `https://app.misoca.jp/oauth2/applications`、認可は `/oauth2/authorize`、交換と更新は `/oauth2/token`。APIには `Authorization: Bearer <access_token>` を送る。`read` は照会、`write` は照会も含む。公開仕様ではアクセストークン有効期間は1日。シークレット、リフレッシュトークンはCLBサーバーで管理する。認可を受けたユーザーが変わった場合は、保留中の作成ジョブを新しい宛先に引き継がない。

| 用途 | メソッドとv3相対パス | 結果・実装上の意味 |
|---|---|---|
| 認証確認 | `GET /user/me` | `id` と `email`。検証ユーザーIDを照合。メールアドレスを業務キーにしない |
| 取引先・送り先 | `GET /contact_groups`、`GET /contact_group/{id}`、`GET /contacts`、`GET /contact/{id}` | 請求書作成の `contact_id` は送り先ID。取引先グループIDと別。同じ取引先の2部署を試す |
| 品目 | `GET /dealing_items`、`GET /dealing_item/{id}` | 品目選択に利用。商品在庫・引当数量の照会とは別機能 |
| 請求書一覧・詳細・PDF | `GET /invoices`、`GET /invoice/{id}`、`GET /invoice/{id}/pdf` | 一覧からIDを選択して詳細・バイナリを取得。金額・消費税・明細はMisocaが返した値を照合 |
| 請求書作成 | `POST /invoice` | `issue_date` と `contact_id` が必須。`items[]` に名前・数量・単価・税区分など。成功は201、応答の `id` を保存 |
| 限定された状態変更 | `PUT/DELETE /invoice/{id}/paid`、`…/submitted`、`…/trashed` | 項目によって状態を設定／解除。請求済マークは顧客への送信完了証明ではない。公開定義には請求書本文を任意に上書きする汎用PUTは見当たらない |
| 見積書・納品書 | `GET /estimates`、`POST /estimate`、`GET /estimate/{id}/pdf`。納品書は `GET /delivery_slips`、`POST /delivery_slip`、`GET /delivery_slip/{id}/pdf` | 次段階の帳票作成。見積書の外部配信や請求書の郵送には別の操作があり、初版の作成テストでは使わない |

### 一覧と書込の境界

`GET /invoices` のページは1始まり。既定25件、この操作の `per_page` は1～100。次ページは `Link` の `rel="next"` をたどる。同じ公式HTTPSホスト・APIパスだけに認証を送る。`updated_at_from/to` は公開定義で `YYYY/MM/DD`。`condition` は件名・取引先名・番号等を含むキーワード検索で、外部キーの完全一致検索に代用できない。`type=untrashed` は未処理と処理済みを含み、ごみ箱を除く。

取込同期では直近の日付範囲を重ね、IDで重複排除し、既知IDのごみ箱状態も別に照合する。日付条件だけで同日時刻の全変更を取りこぼさない保証は置かない。レスポンスに `lock_version` はあるが、請求書作成の冪等キーや条件付きの本文更新契約は公開定義で未確認。401は再認可・トークン更新、429が返った場合は待機。作成後に応答を失った場合は照合待ちにする。[公式の操作定義](https://app.misoca.jp/api/v3/swagger_doc)

[CLB設計](Misoca-Design.md) ／ [アカウント登録と実機確認](Misoca-Live.md)
