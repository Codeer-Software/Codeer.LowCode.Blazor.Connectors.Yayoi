# Codeer.LowCode.Blazor.Connectors.Yayoi

[Elaphos](https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Manual) (NuGet: `Codeer.LowCode.Blazor`) を弥生の製品につなぐコネクターです。機能は 3 つで、どれか 1 つだけでも使えます。

| 機能 | できること | 文書 |
|---|---|---|
| Misoca | Misoca (弥生の請求書のサービス) の取引先・送り先・品目・請求書・見積書・納品書と書類の明細を、モジュールのデータソースにする。一覧・検索・詳細・作成と、請求書の状態の更新 (請求済・入金済)・削除 (ごみ箱へ移す / 非表示) が Misoca の読み書きになる。書類の PDF も取れる | [Docs/Misoca.md](Docs/Misoca.md) |
| 弥生販売 | 弥生販売が出力したファイル (得意先台帳・商品台帳・受注明細・売上明細) を読んで検査する。受注伝票・売上伝票・得意先台帳・商品台帳の取り込みファイルを書く | [Docs/YayoiFiles.md](Docs/YayoiFiles.md) |
| 弥生会計 Next | 仕訳のインポートファイルを書いて検査する | [Docs/YayoiFiles.md](Docs/YayoiFiles.md) |

> **0.1.0 は、どの機能も実物 (Misoca のアカウント・弥生販売・弥生会計 Next) での確認が済んでいません。**
> 確かめてあるのは、公開の資料から作ったモックと作り物のファイルを相手にした自動テストまでです ([Docs/TODO.md](Docs/TODO.md))。

## パッケージ

| パッケージ | 入れる先 |
|---|---|
| `Codeer.LowCode.Blazor.Connectors.Yayoi.Server` | アプリ (サーバー)。3 つの機能の全部 |
| `Codeer.LowCode.Blazor.Connectors.Yayoi.Designer` | デザイナ。Misoca を使うときだけ (AI 用の仕様・接続文字列のデザインチェック) |

画面 (クライアント) 用のパッケージはありません。

## Misoca

データソースに Misoca の接続を書きます (値は例)。

```json
{
  "Name": "Misoca",
  "DataSourceType": "Connector",
  "ConnectionString": "Provider=Misoca;ClientId=<アプリケーションの ID>;ClientSecret=<シークレット>;TokenFile=C:\\AppData\\misoca-token.json"
}
```

アプリとデザイナの `DbAccessor` (Codeer.LowCode.Blazor.DbAccess の型) の `Connectors` に、Misoca のコネクターを渡します。

```csharp
//アプリ (サーバー)
var dbAccess = new DbAccessor(dataSources)
{
    Connectors = MisocaConnection.FromDataSources(dataSources).Select(e => new MisocaConnector(e)).ToArray(),
};

//デザイナ
var dbAccess = new DbAccessor(dataSources) { Connectors = MisocaDesignerInitializer.CreateConnectors(dataSources) };
```

最初の認可 (トークンのファイルを作る)・設定の項目・表と列・制限は [Docs/Misoca.md](Docs/Misoca.md) にあります。

## 弥生販売・弥生会計 Next

どちらも**ファイルの読み書きと検査をするライブラリ**です (データソースではありません)。ファイルを受け取る・渡す画面と、読んだ行の保存はアプリ (ホスト) が作ります。

```csharp
//弥生販売が出力した受注明細を読む
var result = YayoiHanbaiReader.ReadOrderLines(bytes);
if (!result.IsAccepted)
{
    foreach (var error in result.Errors) Console.WriteLine($"{error.LineNumber} 行目 {error.ColumnName}: {error.Kind}");
    return;
}
foreach (var slip in result.Content.Slips) { /* 伝票ごとに保存する */ }

//弥生会計 Next の仕訳のインポートファイルを書く
var written = YayoiKaikeiJournalWriter.Write(journals);
if (written.IsAccepted) foreach (var file in written.Files) { /* file.Content を渡す */ }
```

使い方と制限は [Docs/YayoiFiles.md](Docs/YayoiFiles.md) にあります。

## サンプルアプリ

`Source/Example` に、3 つの機能を組み込んだ Web アプリとデザイナ・デザインの見本があります (Misoca のモックで動きます)。
請求書の一覧・作成・請求済 / 入金済・ごみ箱・PDF、Misoca の最初の認可の口、弥生販売のファイルの取込 (検査・同じファイルの 2 度目を断る)、受注取込ファイルと仕訳のファイルの作成を試せます。
動かし方は [Docs/Example.md](Docs/Example.md) にあります。

## 制限

- Misoca の更新は請求書の状態 (請求済・入金済) だけ、削除は請求書・取引先・送り先だけです (Misoca の公開の API に汎用の更新・削除が無いため)。請求済にすると、Misoca の設定によっては請求書が弥生会計 Next に送られます ([Docs/Misoca.md](Docs/Misoca.md))
- Misoca の明細の表は読むだけです (書くのは親の書類の明細の列)。メールの送付・郵送はできません
- Misoca の絞り込みは、ID の指定のほかはアプリの側で行います (表の行を全部読みます。上限は既定で 5,000 行)
- 弥生販売の列の並びは弥生販売 27 の項目一覧から作りました。ほかの版は列の並びの定義を渡して読みます
- 弥生会計 Next の文字コードは公式の資料に記載が無いため、設定で選べるようにしてあります (既定は Shift-JIS)
- 弥生会計 Next が出力した仕訳を読む機能はありません
- 弥生販売は売上の同じ伝票番号を受け付けるので、売上伝票のファイルを 2 度取り込むと 2 重に登録されます。2 度目を止めるのはアプリの仕事です

## 文書

- [Docs/Misoca.md](Docs/Misoca.md) — Misoca の設定・最初の認可・表と列・できないこと
- [Docs/YayoiFiles.md](Docs/YayoiFiles.md) — 弥生販売・弥生会計 Next のファイル連携
- [Docs/Example.md](Docs/Example.md) — サンプルアプリの動かし方
- [Docs/MisocaMock.md](Docs/MisocaMock.md) — 開発用の Misoca のモック
- [Docs/TestEnvironment.md](Docs/TestEnvironment.md) — 実物の Misoca を相手にしたテストの流し方
- [Docs/Handover.md](Docs/Handover.md) — 開発を引き継ぐ人向け ([CLAUDE.md](CLAUDE.md) に設計の全部)
- [Docs/TODO.md](Docs/TODO.md) — 残っている作業

## ライセンス

MIT License
