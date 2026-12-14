# Misoca ｜ CLB受注から請求書を1件作成する設計

**公開NuGet**　`Codeer.LowCode.Blazor.Connectors.Yayoi`。Misocaの機能として、認証・照会・請求書作成・PDF取得をサーバー上で行う。表定義と説明も同じNuGetに含め、Designerホストが登録する。Misocaだけを利用する構成では、販売・会計のファイル設定は不要。

## 業務操作とCLBへの登録

| CLB側 | Misoca側・受入条件 |
|---|---|
| 得意先選択→送り先選択 | `ContactGroup` と `Contact` を別表にする。CLB得意先に部署別の送り先IDを対応付け、表示名の一致で自動確定しない |
| 請求書一覧→詳細→PDF | `Invoice`、読み取り用 `InvoiceLine`。親IDと明細の表示順を保持。PDFはサーバーがCLBレコード閲覧権限を再確認してからストリームで返す |
| CLB受注の「請求書を作成」 | 行単位の汎用Insertではなく、受注版・送り先・日付・全明細を一括で `POST /invoice`。作成とメール送信・郵送・請求済変更を別操作として表示 |
| 構造化検索 | `MisocaConnector : IDataSourceConnector` を接続ごとに生成。`SelectAsync(ConnectorSelectQuery)` はID完全一致、確認済みの日付・状態・送り先関連フィルターだけを委譲。未対応の条件、任意JOIN、全件を根拠にできない集計は明示的に非対応 |
| 配信系の副作用 | 外部送信・郵送・入金済変更は初版対象外。特に「請求済」は弥生会計 Nextへの自動送信設定と組み合わせると別製品にデータが移るため、単なるUIフラグとして扱わない |

現在のKintone同様、ホストの1個の `DbAccessor.Connectors` に他社コネクタとともに登録し、接続名で解決する。`GetTableDefinitionsAsync` は対象の固定スキーマと対応操作を返す。各顧客の認可情報はServer側で分離。専用設定例は `Name=MisocaDev, ExpectedUserId=<検証ID>, CredentialRef=Misoca/Dev`。顧客のトークンや帳票本文をデザイン定義に保存しない。[参照した既存実装](https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.Kintone/blob/3676f3700cd3495d63661ba077b851de7b0ff900/Source/Codeer.LowCode.Blazor.Connectors.Kintone.Server/KintoneConnector.cs)

## 金額と再実行

- `quantity`、`unit_price`、返却金額をC#では `decimal` で処理し、日付は業務日として扱う。税種別はCLBの名称から推測せず明示的に対応付ける。請求書の税額・税込合計はMisocaの丸め後の応答を保存する。
- 請求要求キーは `(CLBテナント, 接続, 受注ID, 受注版, 請求回)`。分割請求を行うときの「請求回」は業務上明示する。作成予定と明細スナップショットを同じローカルトランザクションで保持し、一意制約で連打や並行処理を抑える。
- ワーカーは要求を1回獲得し、201＋IDで完了。応答消失・送信中のプロセス停止は「結果不明」。担当者は同じ送り先、件名の照合用番号、日付、全明細、税込額でMisoca画面と照合し、既存IDに紐付ける。キーワード検索1件だけを根拠に再POSTしない。
- ユーザーが見積明細を変更しても発行済みPDFを暗黙に差し替えない。既に作った請求書との差と、次の業務操作を画面に出す。

| テスト | 期待値 |
|---|---|
| 同名取引先・別部署、同一受注で2回クリック | 予定した送り先に1件。異なる接続の証憑を返さない |
| 標準税率と軽減税率のテスト明細、端数 | 各行・税合計・PDF金額がMisoca画面と一致 |
| 読取権限のみ／期限切れ／201後に接続断 | 無断でwriteへ昇格しない。結果不明のとき二重作成しない |
| 2ページ以上・ごみ箱・権限を失った利用者 | 一覧からの漏れや二重計上を判別。PDFの直接URL経由でも認可を実行 |

[API](Misoca-API.md) ／ [実環境手順](Misoca-Live.md)
