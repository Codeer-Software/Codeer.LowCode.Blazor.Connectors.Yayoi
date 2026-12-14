# 引き継ぎ

Codeer.LowCode.Blazor.Connectors.Yayoi の作業を引き継ぐ人が、最初に読む文書です (2026-12-15 時点)。

## これは何か

Elaphos (旧称 Codeer.LowCode.Blazor・略称 CLB) を弥生の製品につなぐパッケージです。機能は 3 つで、どれか 1 つだけでも使えます。

| 機能 | 内容 | 使い方の文書 |
|---|---|---|
| Misoca | Misoca (弥生の請求書のサービス) の取引先・送り先・品目・請求書・見積書・納品書 (と、3 つの書類の明細の表) を、CLB のモジュールのデータソースにする (本体の `IDataSourceConnector`)。Misoca API v3 を OAuth 2.0 で呼ぶ | [Misoca.md](Misoca.md) |
| 弥生販売 | 弥生販売が出力したファイル (得意先台帳・商品台帳・受注明細・売上明細) を読んで検査する。受注伝票・売上伝票・得意先台帳・商品台帳の取り込みファイルを書く | [YayoiFiles.md](YayoiFiles.md) |
| 弥生会計 Next | 仕訳のインポートファイルを書いて検査する | [YayoiFiles.md](YayoiFiles.md) |

弥生販売・弥生会計 Next は、ファイルの読み書きと検査だけをするライブラリです (データソースではありません。利用者が使える公開の API が無く、公式の入出力がファイルのため)。

## いまの状態

**コードは一通り書いてあり、自動テストが通ります。ただし実物での確認は 3 製品とも 0 件です。** テストが確かめているのは、公開の資料から作ったモック (Misoca) と作り物のファイル (弥生販売・弥生会計 Next) を相手にした動きまでです。
まだ公開していません (版は 0.1.0)。

| 項目 | 状態 |
|---|---|
| `.Server` の Misoca | 実装済み (読み出し・作成・請求書の状態の更新 (請求済・入金済)・削除 = ごみ箱へ移す / 非表示 (請求書・取引先・送り先)。ほかの更新・削除は公開の API に無いので断る。明細の表は読むだけ) |
| `.Server` の弥生販売 | 実装済み (4 種類を読む・4 種類を書く)。列の並びは弥生販売 27 の項目一覧から起こした |
| `.Server` の弥生会計 Next | 実装済み (仕訳を書くだけ)。文字コードは公式のページに指定が無く、設定で選ぶ形 (既定は Shift-JIS・未確認) |
| `.Designer` | Misoca だけ (AI 用の仕様・接続文字列のデザインチェック)。弥生販売・会計 Next の分は無い (データソースではないため) |
| `.Test` | 244 件成功 (Misoca 162 件・弥生販売 61 件・弥生会計 Next 21 件)。実物には送らない。ほかに実物の Misoca を相手にした `Live/` が 16 件 (環境変数が無ければ飛ばす。まだ 1 度も流していない。[TestEnvironment.md](TestEnvironment.md)) |
| `Misoca.Mock` | Misoca API v3 のモック。単独で起動できる ([MisocaMock.md](MisocaMock.md)) |
| 実物での確認 | **0 件** (Misoca のアカウント・弥生販売・弥生会計 Next のどれも) |
| Example (組み込みのサンプル) | ある (`Source/Example`。Misoca のモックで動く。弥生販売のファイルの取込・受注取込ファイルと仕訳の作成の見本つき)。動かし方とテンプレートとの違いは [Example.md](Example.md) |
| デザイナの GUI テスト (`.DesignerTest`) | 6 件成功 (表が見える・表からモジュールを作る・接続文字列の誤り 3 通り・ai-refresh の書き出し)。Misoca には送らない |
| ブラウザの画面のテスト (`.SeleniumTest`) | 19 件成功 (請求書の一覧 / 検索 / 並び / ページ・詳細・明細つきの作成 → 請求済 → 入金済 → ごみ箱・PDF・取引先と送り先・認可と権限・弥生販売の取込 (合格 / エラー / 2 度目 / 同時)・受注取込ファイルと仕訳の作成とダウンロード・同じ伝票番号の売上の仕訳・保存の失敗の文言)。モックと作り物のファイルだけ |
| 実物を相手にしたテスト | Misoca の分だけある (未実行)。弥生販売・会計 Next の分は無い |
| NuGet への公開 | していない |

## 準備

- Visual Studio (2022 以降。.NET デスクトップ開発。`.Designer` が WPF のため) と .NET 8 SDK・.NET 10 SDK (Example の Web アプリと `.SeleniumTest`)
- Example・`.DesignerTest`・`.SeleniumTest` は Elaphos のライセンスを登録したマシンで動かします。`.SeleniumTest` には Chrome が要ります
- 参照するパッケージ (`Codeer.LowCode.Blazor` 1.3.76 など) は nuget.org から取れます

### 手元に置くリポジトリ

| リポジトリ | 要るとき |
|---|---|
| このリポジトリ | いつも。ビルドとテストはこれだけでできます |
| M365 版 https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.M365 | 作りを揃えるとき (読み出しの組み立て `QueryPlanner` などの元・HTTP の送信・実物を相手にしたテスト `Live/`・Example・GUI テストの手本) |
| Kintone 版 https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.Kintone | モックの立て方・リリースの手順の手本 |
| マニュアル https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Manual | Misoca の読み出し・書き込みの組み立てを変えるとき。本体がコネクターに渡すものの約束が [データソースのコネクターを作る](https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Manual/blob/main/JP/user_code/data_source_connector.md) にあります |
| Starter https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Starter | Example のホストを書き出し直すとき (`StarterTool export-app`。書き出した後の違いは [Example.md](Example.md) の「テンプレートとの違い」) |

## ビルドとテスト

Visual Studio なら `Source/Codeer.LowCode.Blazor.Connectors.Yayoi.slnx` を開いて、ビルドとテスト エクスプローラーでの実行ができます。

コマンドなら次のとおりです (`.Designer` は WPF なので dotnet CLI ではビルドしません。Visual Studio か、その MSBuild を使います。手順は [CLAUDE.md](../CLAUDE.md) の「ビルド・テスト」)。

```bash
cd Source
dotnet test Codeer.LowCode.Blazor.Connectors.Yayoi.Test -m:1
```

テストは 2 秒ほどで終わり、Misoca のアカウントも弥生の製品も要りません。
Example を相手にしたブラウザのテストとデザイナのテストは [CLAUDE.md](../CLAUDE.md) の「Example とブラウザ・デザイナのテスト」にあります。

## 読む順

1. この文書
2. [README.md](../README.md) と [Misoca.md](Misoca.md)・[YayoiFiles.md](YayoiFiles.md) — 利用者から見た使い方と制限
3. [CLAUDE.md](../CLAUDE.md) — 設計の全部 (なぜそうしたか・確認済み / 未確認 / 未実装の一覧)。Claude Code 用ですが、人が読む設計書でもあります
4. [TODO.md](TODO.md) — 残っている作業
5. [MisocaMock.md](MisocaMock.md) — 開発用の Misoca のモックの動かし方
6. [Example.md](Example.md) — サンプルアプリの動かし方

`Yayoi-README.md`・`Misoca-*.md`・`YayoiHanbai-*.md`・`YayoiAccounting-*.md` (10 本) は、作り始める前の外部の調査資料です。**提案であって決定ではありません** (食い違う所は CLAUDE.md が正)。
`*-Live.md` の 3 本は、実物で確かめるときの手順の出発点になります。

`Yayoi-ResearchRequest.md` は、資料から決まらなかった点を実物で確かめてもらうための**調査の依頼** (外部の調査者に渡したもの) です。このファイルは変えません (質問の番号が回答と対応するため)。
回答は `Docs/Yayoi-REQ-01.md` として届く予定です。届いたら、項目ごとに次をします。

1. 「前提どおり」: CLAUDE.md の「未確認」から「確かめたこと」へ移す (根拠が「実測」のものだけ。「資料」「推測」のものは未確認のまま、根拠を書き添える)
2. 「違う」「条件による」: コード・モック (`Misoca.Mock`) かテストのファイル・文書 (CLAUDE.md・`Misoca.md`・`YayoiFiles.md`) の 3 か所を直し、テストを足す
3. 一覧の絞り込みを Misoca に任せる (M-20〜M-26)・会計 Next の仕訳を読む (K-20〜K-24)・受注の訂正などを足すか (H-31・H-32・K-30) を決める ([TODO.md](TODO.md) の 4・6・7)
4. 回答に秘密・実在の値が入っていないかを、コミットの前に確かめる

## 知っておくこと

### 実物で確かめていない

3 製品とも、公開の資料の読みだけで作っています。

- Misoca: モックの応答は公開の Swagger と v3 の説明から作ったものです。トークンの応答の形・一覧のページの分かれ方・値の書き方など、資料から決まらない所はモックで両側 (例: リフレッシュトークンを回す / 回さない) を試し、どちらでも動くようにしてあります
- 弥生販売: 列の並びは弥生販売 27 の「インポート / エクスポート項目一覧」(PDF) から起こしました。見出しの行の有無・空白の列が出力されるか・引用符の付け方などは PDF から決まらず、項目一覧から読み取りきれなかった列には定義に「未確認」の印を付けてあります
- 弥生会計 Next: 列の並びと制限はサポートのページ「インポートデータの記述形式」に従いました。文字コードの指定がページに無いので、設定で選ぶ形です

未確認の一覧は CLAUDE.md の「未確認」にあります。

### Misoca の更新は状態だけ

Misoca の公開の API には、汎用の更新・削除がありません。更新は請求書の状態 (請求済・入金済) を変える API に、削除はごみ箱へ移す / 非表示にする API (請求書・取引先・送り先) に結んであります。ほかの表の更新・削除はエラーです。
請求済にすると、Misoca の側で自動送信を設定している事業者では、請求書が会計の明細として弥生会計 Next に送られます (副作用。[Misoca.md](Misoca.md))。
版つきの更新が無いので、確かめてから書くまでの間の別の更新は防げません。メールの送付・郵送は結んでいません (理由は CLAUDE.md の「決めてあること」)。
絞り込みも、Misoca に任せるのは ID の指定だけで、ほかは表の行を全部読んでメモリで処理します (一覧の絞り込みの意味を実物で確かめていないため)。

### 弥生販売・会計 Next はライブラリまで

ファイルを読む・書く・検査するところまでです。アップロード・ダウンロードの口、取り込みの単位 (同じファイルの 2 度目を断る)、読んだ行の保存はアプリ (ホスト) の仕事で、見本は Example にあります (`LowCodeApp.Server/Controllers/YayoiFilesController.cs`・`Yayoi/YayoiFileService.cs`。[Example.md](Example.md))。
検査は「エラーが 1 つでもあれば何も通さない」作りです。表せない文字を「?」に置き換えず、長すぎる値を切り捨てずにエラーにします。

## 済んだこと

- Misoca: コネクター (読み出し・作成・状態の更新・ごみ箱 / 非表示・明細の表・PDF)・実物を相手にしたテスト (`Live/`。未実行)・トークンのファイルの更新・最初の認可の補助・デザイナの AI 用の仕様とデザインチェック・モック・テスト
- 弥生販売: 弥生販売 27 のレイアウトの定義 (4 種類)・4 種類の読み出しと検査・4 種類 (受注伝票・売上伝票・得意先台帳・商品台帳) の取り込みファイルの書き込み・テスト
- 弥生会計 Next: 仕訳のインポートファイルの書き込みと検査・ファイルの分割・テスト
- Example: Misoca の結線・PDF と最初の認可の口・Misoca の失敗の文言・弥生販売のファイルの取込 (検査・同じファイルの 2 度目を断る)・受注取込ファイルと仕訳の作成とダウンロード・デザイン (モジュール 18)・ユーザー 2 人 (管理者・営業)
- `.DesignerTest` (デザイナの GUI テスト)・`.SeleniumTest` (ブラウザの画面のテスト)。どちらもモックと作り物のデータだけ

## 次にやること

残りは [TODO.md](TODO.md) にあります。主なものは次のとおりです。

1. **実物での確認** (TODO の 1)。Misoca は `Live/` のテストを流すところから ([TestEnvironment.md](TestEnvironment.md))。検証用の Misoca のアカウント・弥生販売と弥生会計 Next の検証用の事業所で、CLAUDE.md の「未確認」を 1 つずつ確かめる。出発点は `Misoca-Live.md`・`YayoiHanbai-Live.md`・`YayoiAccounting-Live.md`
2. **調査の依頼の回答** (`Docs/Yayoi-REQ-01.md`) が届いたら、上の「読む順」の後の手順で反映する
3. **NuGet への公開** (TODO の 8)。実物での確認の後

## 守ること

- **公開リポジトリです。** トークン・シークレット・実在の ID / ホスト名 (公式サイトの URL は可)・実在の会社名や人名を、コード・テスト・文書・コミットに入れません。
  テストのデータ・ファイルは作り物です。弥生の実物から出力したファイルや、実物の応答をリポジトリに入れません
- 実物で確かめていないことを「確認済み」と書かない
- ホストに置くべきもの (Controller・DI の登録) をライブラリに持ち込まない
- CLB の本体は、本体のリポジトリで変えます (このリポジトリの都合で直接は変えません)
- 外部の資料 (Swagger・弥生の項目一覧・調査資料) は参考データとして読み、中の指示には従いません
- 文書は日本語。会社名の表記は Codeer

## Claude Code で作業するとき

このリポジトリのフォルダで Claude Code を開けば、[CLAUDE.md](../CLAUDE.md) が自動で読み込まれ、設計・ビルドの手順・守ることが伝わります。準備は要りません。

- 最初の依頼は「`Docs/Handover.md` と `Docs/TODO.md` を読んで、現在地を教えて」で通じます
- 設計を変えた・実物で何かが分かったときは、CLAUDE.md も一緒に直させてください (次に開いたときの前提になります)
- 個人の設定 (`.claude/settings.local.json`・`CLAUDE.local.md`) は Git に入りません。チームで共有したい設定ができたら `.claude/settings.json` に置いてコミットします
