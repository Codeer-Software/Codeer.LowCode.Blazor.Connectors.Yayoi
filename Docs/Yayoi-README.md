# CLBと弥生 ｜ API・設計・実環境ガイド

2026-12-11。CLBで受注・請求を行い、取引先が利用中の弥生製品へつなぐための設計。相手製品の呼び方は営業時にも確認する。「弥生を使っている」だけでは、現場に受注を渡したいのか、請求書を作りたいのか、経理に仕訳を渡したいのかが決まらない。

**公開NuGet**　`Codeer.LowCode.Blazor.Connectors.Yayoi` を1回追加し、利用する製品の機能だけを設定する。3機能は同じバージョンで配布し、同じCLBアプリで併用できる。

| 顧客がしたいこと | パッケージ内の機能 | API・方式 | CLB設計 | 実環境 |
|---|---|---|---|---|
| 二重入力をなくし、受注・売上を販売管理と共有したい | 弥生販売の得意先・受注・売上ファイル連携 | [公開仕様とSDKの条件](YayoiHanbai-API.md) | [入出力と二重登録対策](YayoiHanbai-Design.md) | [Windows体験版](YayoiHanbai-Live.md) |
| CLBの受注から請求書を発行し、PDFを確認したい | Misoca REST API | [エンドポイント・OAuth](Misoca-API.md) | [送り先・請求書・PDF](Misoca-Design.md) | [無料プランとPowerShell](Misoca-Live.md) |
| 売上を経理の帳簿に取り込みたい | 弥生会計 Next向け仕訳出力 | [CSVと標準連携](YayoiAccounting-API.md) | [仕訳と照合](YayoiAccounting-Design.md) | [会計Nextでの確認](YayoiAccounting-Live.md) |

**営業の優先順位**　販売・在庫の顧客には弥生販売。まず1枚の受注伝票を2行明細で往復させ、どこまで再入力を減らせるかを見せる。公開APIを使った短期デモはMisocaで、受注→請求書作成→PDF取得を見せる。経理への転記が目的なら、Misocaを使う顧客には既存のMisoca→会計Next連携、自社CLBで売上を確定する顧客には仕訳ファイルを提案する。

**実装の単位**　弥生販売のデスクトップ入出力、MisocaのOAuthとオンライン照会、仕訳CSVは同一NuGet内で個別に有効化する。Misocaのみ利用する場合はOAuthだけを設定し、弥生販売・会計のCSVだけを使う場合はMisocaの認可も外部通信も不要。DesignerとServerから同じパッケージを参照し、WPFに依存する画面登録はDesignerホスト側に置く。Misocaには構造化問い合わせを受ける `IDataSourceConnector` を設ける。ファイルを扱う2製品は、インポート・エクスポートと確認結果を明示する。取込済みデータの照会にはCLBの既存SQL機能が使える。

**調査結果と未検証事項**　確認したのは弥生販売27の版別項目表、パートナー制度、MisocaのOAuth・Swagger JSON、弥生会計Nextの取込・出力と公式連携。3製品とも新規アカウント作成、実際の請求書発行、伝票・仕訳取込、SDKの入手は行っていない。各実環境手順の最終ステップを、CLB実装後の受入条件として使う。
