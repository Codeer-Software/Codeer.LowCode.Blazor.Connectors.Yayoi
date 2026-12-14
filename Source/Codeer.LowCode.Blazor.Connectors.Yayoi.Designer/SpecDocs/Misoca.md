# Misoca (弥生の請求書のサービスの取引先・品目・書類をモジュールにする)

「Misoca の請求書を一覧したい」「Misoca に請求書を作りたい」「請求書を入金済にしたい」と言われたらこれ。
データソースが Misoca のモジュールは、**DB のテーブルに結び付けたモジュールと同じ作り**で、読み書きの先が Misoca (Misoca API v3) になる。
専用のフィールド・スクリプトは無い。URL・JSON・SQL を書くことも無い。

Misoca のデータソースかどうかは、データソースの `ConnectionString` が `Provider=Misoca;` で始まることで分かる (`DataSourceType` は `Connector` と書かれている)。
接続文字列は秘密の値 (トークン・シークレット) を含むので、デザインのファイルに書かない・書き換えない。直す必要があればユーザーに頼む。

表と列は決まっている (下の「表と列」)。メタ情報のファイルや、表の定義を更新するメニューは無い。

## モジュールの作り方

DB のテーブルからモジュールを作るのと同じ手順 (テーブルの定義を読んで、列からフィールドを作る)。

| モジュールの設定 | 書く値 |
|---|---|
| `DataSourceName` | Misoca のデータソース名 |
| `DbTable` | 下の表名 (`contact_groups`・`contacts`・`dealing_items`・`invoices`・`estimates`・`delivery_slips`・明細の表 `invoice_items`・`estimate_items`・`delivery_slip_items`。小文字のまま) |
| フィールドの `DbColumn` | 下の列名 (Misoca の項目名のまま。入れ子の項目は `body_notes` のように `親_項目`) |
| Id フィールド | `DbColumn` は `id` (どの表でも同じ) |
| `CanCreate` | 作るなら true (明細の表は false) |
| `CanUpdate` | 請求書 (`invoices`) で状態を変えるなら true。ほかの表は **false** (下の「保存」) |
| `CanDelete` | 請求書・取引先・送り先で、ごみ箱へ移す / 非表示にするなら true。ほかの表は **false** |

- Id は Misoca が採番する。Id フィールドを手入力にしない (既定のまま)
- フィールドの `DisplayName` (ラベル) には、下の表の「意味」を短くしたものを使う
- 使う列だけをフィールドにする
- 一覧には表示件数 (ページング) を付ける

### 列の種類とフィールド

| 種類 | フィールド |
|---|---|
| `String` | TextField。値の決まった列 (`tax_option`・`tax_type` など。意味の欄に値の一覧がある) は SelectField + Enum にしてよい (`Members` の `Value` に値をそのまま) |
| `Integer` | NumberField (`Format` は `#,0`)。ほかの表を指す列は下の「リンク」 |
| `Decimal` | NumberField。金額は `#,0`、単価・数量は小数を持つので `#,0.##` |
| `Date` | DateField |
| `DateTime` | DateTimeField。**`SaveAsUtc` は true** (Misoca の日時は時点) |
| `Bool` | BooleanField |
| `Json` | 明細 (`items`) は下の「明細」。それ以外 (`bank_accounts` など) は TextField で `IsViewOnly: true` |

- 「作成で書ける」に ○ の無い列は、フィールドを `IsViewOnly: true` にする (作成で値を入れても送らない)。ただし請求書の状態の列 (`invoice_status`・`payment_status`・`invoice_payment_history_last_paid_on`) は更新で書ける (下の「状態の更新」)
- `created_at`・`updated_at` を見せるなら、フィールド名を `CreatedAt`・`UpdatedAt` にしない (システムのフィールドになる)。`RegisteredAt`・`ModifiedAt` のような名前の DateTimeField (`IsViewOnly: true`・`SaveAsUtc: true`) にする
- 添付ファイルは扱えない (FileField・ImageField は結べない)

### リンク (ほかの表を指す列)

| 列 | 指す先 |
|---|---|
| `contacts.contact_group_id` | `contact_groups` の `id` (取引先) |
| `invoices.contact_id`・`estimates.contact_id`・`delivery_slips.contact_id` | `contacts` の `id` (送り先) |
| `invoice_items.invoice_id`・`estimate_items.estimate_id`・`delivery_slip_items.delivery_slip_id` | 親の書類の `id` |

- 相手の表のモジュールがあれば LinkField にする: `DbColumn` はその列、`SearchCondition.ModuleName` は相手のモジュール、`ValueVariable` は `Id.Value`、`DisplayTextVariable` は相手の `recipient_name` のフィールド
- 取引先の詳細に送り先の一覧を出すのは、DB のテーブルの親子と同じ ListField (条件は「送り先の `contact_group_id` のリンク = 取引先の `Id`」) で書ける。表示するだけにする (`CanCreate`・`CanUpdate`・`CanDelete` は false。子は親と一緒に保存されない)
- 書類の `recipient_name`・`recipient_title`・`recipient_notes`・`body_recipient_*` は、作成のときに Misoca が送り先から写す (読み取り専用)

### 明細 (`items`)

請求書・見積書・納品書の明細は、親の行の `items` 列に JSON の配列で入っている。**読むのは明細の表、書くのは親の `items` 列**:

- **書く (作成のとき)**: DB の JSON の列の一覧と同じ作り。親のモジュールに ListField を置き、`DbColumn` は `items`、`SearchCondition.ModuleName` は明細の行のモジュール、`SearchCondition.LimitCount` は null。明細の行のモジュール (`DataSourceName`・`DbTable` は書かない) は、先頭に JsonField (ノードは下の項目) を置き、ノードに結線したフィールドを並べる
- 明細の項目: `name` (品名)・`quantity` (数量)・`unit_price` (単価)・`unit_name` (単位)・`tax_type` (消費税区分)・`price` (金額。Misoca が計算する。読み取り専用)。請求書だけ `transaction_date` (納品日)・`excluding_withholding_tax` (源泉徴収の対象外) もある
- 作成のときに送るのは上の項目のうち `price` 以外 (金額と合計・消費税は Misoca が計算する)
- **読む (一覧・検索・集計)**: 明細の表 (`invoice_items`・`estimate_items`・`delivery_slip_items`) をモジュールにする。1 行が明細 1 行。列は `id` (「親の ID:順番」の文字。例 `5002:1`)・親の ID (`invoice_id` など)・`line_number` (1 から)・明細の項目。全部読み取り専用 (`CanCreate`・`CanUpdate`・`CanDelete` は false)
- 明細の表で親の ID (`invoice_id` など) か `id` を「一致」「値のどれか」(20 個まで) で絞ると、その親だけを読む。それ以外の条件では親の表を全部読んで開く (行が増えるほど遅い)
- 明細の項目で親を検索するのは、親のモジュールに明細の表の一覧 (ListField。条件は「明細の親の ID のリンク = 親の `Id`」・表示するだけ) を置き、一覧の項目での条件にする
- 明細の表の既定の並びは `id` の文字の順 (`10:1` が `9:1` より前になる)。親と順番で並べるなら、並びに親の ID と `line_number` を書く

## 検索・並び

- 条件・並び・ページ・件数・集計は、DB のテーブルのモジュールと同じように書ける (リンク越しの項目・一覧の項目での条件も)
- ただし Misoca に渡して絞れるのは **`id` の一致 (値のどれか 20 個まで)** だけ。それ以外の条件・並び・件数は、表の行を全部読んでからアプリの側で処理する。行が増えるほど遅くなる
- 1 回の読み出しで Misoca から受け取る行が上限 (接続文字列の `MaxRows`、既定 5000) を超えるとエラーになる
- 文字の一致 (=) は大文字・小文字を区別する。部分一致は区別しない
- `Json` の列は条件・並びに使わない
- ごみ箱の書類 (`trashed_at` に値がある)・非表示の取引先と送り先 (`trashed` が true) は読めない (一覧にも、`id` を指定しても出ない。ごみ箱の書類の明細も出ない)。処理済の書類 (`archived_at` に値がある) は読める。未処理だけを出すなら、一覧の条件に「`archived_at` が空」を入れる
- 明細の表の 1 回の読み出しでは、親の行と開いた明細の行のどちらも `MaxRows` までになる

## 保存

| 表 | 作成 | 更新 | 削除 |
|---|---|---|---|
| `invoices` | ○ | 状態の列だけ (下の「状態の更新」) | ごみ箱へ移す |
| `contact_groups`・`contacts` | ○ | × | 非表示にする |
| `estimates`・`delivery_slips`・`dealing_items` | ○ | × | × |
| 明細の表 | × | × | × |

- Misoca の公開の API に汎用の更新・削除は無い。× の操作はモジュールの `CanCreate`・`CanUpdate`・`CanDelete` を false にする (true にすると保存がエラーになる)
- Misoca への書き込みはトランザクションに入らない。1 行ずつ確定し、後の行で失敗しても先に書いた行は戻らない。1 回の保存で Misoca の行と DB の行を一緒に書く画面を作らない
- 作成で値を入れなかった列は Misoca の既定になる (空の文字は送らない)
- 必須の項目 (書類の `issue_date`・`contact_id`、取引先の `recipient_name`、品目の `name`、送り先の `contact_group_id` か `recipient_name`) は、フィールドの `IsRequired` を true にする
- 送り先を作るとき `contact_group_id` を入れると、名前・敬称・ふりがな・消費税設定は取引先のものになる

### 状態の更新 (請求書)

請求書の更新で書けるのは次の列だけ。ほかの列 (件名・明細など) は作成のあとは変えられない。

| 列 | 値 | Misoca での意味 |
|---|---|---|
| `invoice_status` | 1 / 0 | 請求済にする / 未請求に戻す |
| `payment_status` | 1 / 0 | 入金済にする / 未入金に戻す |
| `invoice_payment_history_last_paid_on` | 日付 | 入金日。`payment_status` を 1 にするときだけ添えられる。保存する値にあればその値 (今と同じ値でも送る)、無ければ読んだ行の値を送る。どちらも空なら入金日を送らず、Misoca の既定に任せる |

- 状態の列のフィールドは NumberField (`Format` は `0`) か、`Members` が `0`・`1` の SelectField にする。`IsViewOnly` にしない
- 入金日だけを変えることはできない (入金済のまま変えるなら、一度未入金に戻してから入金済にする)
- ほかの列のフィールドは `IsViewOnly: true` のままにする (書けない列を変えて保存するとエラーになり、何も書かれない)
- **外への影響**: 請求済にすると、Misoca の側で弥生会計 Next への自動送信を設定している事業者では、請求書が会計の明細として送られる (Misoca の画面で請求済にしたときと同じ)。請求済にするボタン・画面には、そのことを利用者に伝える文を添える
- 請求済と入金済を一度に変えると、Misoca には 2 回に分けて書く。2 回目が失敗すると 1 回目は書かれたまま残る (エラーの文言にどこまで書いたかが出る)
- 楽観ロックを使うなら OptimisticLockingField (`DbColumn` は `lock_version`・`IncrementVersion` は false) を置く。版は Misoca が進める

### 削除 (ごみ箱・非表示)

- 請求書の削除はごみ箱へ移す、取引先・送り先の削除は非表示にする。どちらも読み出しに出なくなる (Misoca の画面からは戻せる)
- 既にごみ箱にある (非表示の) 行・無い行の削除は何もしない
- 見積書・納品書・品目は Misoca にごみ箱へ移す操作が無いので削除できない (`CanDelete` は false)
- 請求書の削除で明細も一緒に見えなくなる (明細は請求書の一部)。明細の表のモジュールに削除を付けない

## やってはいけないこと

- 接続文字列を書き換える
- QueryField のモジュール・ExecuteSqlField を Misoca のデータソースで使う (SQL は実行できない)
- 上の「保存」の表で × の操作を許す (`CanCreate`・`CanUpdate`・`CanDelete` を true にする。保存がエラーになる)
- システムのフィールド (`CreatedAt`・`UpdatedAt`・`Creator`・`Updater`) を Misoca の列に結ぶ (楽観ロックは上の「状態の更新」のとおりなら結んでよい)
- メールの送信・郵送を Misoca に頼む画面を作る (このコネクターではできない)
- 日付の列 (`Date`) を DateTimeField に、日時の列 (`DateTime`) を DateField に結ぶ

## 表と列

列名はすべて `DbColumn` にそのまま書く。どの列も空 (null) になり得る。「作成で書ける」は作成 (新規の保存) のとき。更新で書ける列は上の「状態の更新」。

### `contact_groups` (取引先)
| 列 (`DbColumn`) | 種類 | 作成で書ける | 意味 |
|---|---|---|---|
| `id` | Integer |  | 取引先ID |
| `user_id` | Integer |  | ユーザID |
| `recipient_name` | String | ○ | 取引先名 |
| `recipient_ruby` | String | ○ | ふりがな |
| `recipient_title` | String | ○ | 敬称 |
| `mail_settings_subjects_estimate` | String | ○ | メールの件名:見積書 |
| `mail_settings_subjects_delivery_slip` | String | ○ | メールの件名:納品書 |
| `mail_settings_subjects_invoice` | String | ○ | メールの件名:請求書 |
| `mail_settings_subjects_simplified_invoice` | String | ○ | メールの件名:領収書 |
| `trashed` | Bool |  | 非表示にされたかどうか |
| `trashed_at` | DateTime |  | 非表示にされた日時 |
| `tax_option` | String | ○ | 消費税設定 (USE_SENDER: 自社情報の設定, INCLUDE: 税込表示, EXCLUDE: 税別表示, EXEMPT: 税込表示(免税), NONENTRY: 税別表示(納品書のみ請求時に計算)) |
| `corporate_number` | String |  | 法人番号 |
| `peppol_id` | String | ○ | Peppol ID |
| `lock_version` | Integer |  | 楽観ロックバージョン |
| `created_at` | DateTime |  | 作成日 |
| `updated_at` | DateTime |  | 更新日 |
| `bank_accounts` | Json | ○ | 振込先 (JSON の配列。[{"detail": "..."}]) |

### `contacts` (送り先)
| 列 (`DbColumn`) | 種類 | 作成で書ける | 意味 |
|---|---|---|---|
| `id` | Integer |  | 送り先ID |
| `contact_group_id` | Integer | ○ | 取引先ID (取引先の id) |
| `user_id` | Integer |  | ユーザID |
| `recipient_code` | String | ○ | 管理コード |
| `recipient_name` | String | ○ | 名前 |
| `recipient_ruby` | String | ○ | ふりがな |
| `recipient_title` | String | ○ | 敬称 |
| `recipient_notes` | String | ○ | 担当者 |
| `recipient_mail_address` | String | ○ | メールアドレス |
| `recipient_mail_address_cc` | String | ○ | メールアドレス(CC) |
| `recipient_tel_no` | String | ○ | 電話番号 |
| `recipient_fax_no` | String | ○ | FAX番号 |
| `memo` | String | ○ | 覚え書きメモ欄 |
| `favorited` | Bool |  | お気に入りかどうか |
| `favorited_at` | DateTime |  | お気に入りにした日時 |
| `trashed` | Bool |  | 非表示にされたかどうか |
| `trashed_at` | DateTime |  | 非表示にされた日時 |
| `recipient_zip_code` | String | ○ | 送付先郵便番号 |
| `recipient_address1` | String | ○ | 送付先住所1 |
| `recipient_address2` | String | ○ | 送付先住所2 |
| `recipient_name1` | String | ○ | 送付先名称1 |
| `recipient_name2` | String | ○ | 送付先名称2 |
| `recipient_name3` | String | ○ | 送付先名称3 |
| `recipient_name4` | String | ○ | 送付先名称4 |
| `recipient_title2` | String | ○ | 送付先敬称 |
| `tax_option` | String | ○ | 消費税設定 (USE_SENDER: 自社情報の設定, INCLUDE: 税込表示, EXCLUDE: 税別表示, EXEMPT: 税込表示(免税), NONENTRY: 税別表示(納品書のみ請求時に計算)) |
| `corporate_number` | String |  | 法人番号 |
| `lock_version` | Integer |  | 楽観ロックバージョン |
| `created_at` | DateTime |  | 作成日 |
| `updated_at` | DateTime |  | 更新日 |

### `dealing_items` (品目)
| 列 (`DbColumn`) | 種類 | 作成で書ける | 意味 |
|---|---|---|---|
| `id` | Integer |  | 品目ID |
| `name` | String | ○ | 品番・品名 |
| `unit_price` | Decimal | ○ | 単価 |
| `unit_name` | String | ○ | 単位 |
| `excluding_withholding_tax` | Bool | ○ | 源泉徴収税フラグ |
| `tax_type` | String | ○ | 消費税区分 (USE_SENDER: 自社情報の設定, STANDARD_TAX_10: 10%, REDUCED_TAX_8: 軽減8%, STANDARD_TAX_8: 8%, STANDARD_TAX_5: 5%, EXEMPTED_TAX: 対象外) |
| `lock_version` | Integer |  | 楽観ロックバージョン |
| `created_at` | DateTime |  | 作成日 |
| `updated_at` | DateTime |  | 更新日 |

### `invoices` (請求書)
| 列 (`DbColumn`) | 種類 | 作成で書ける | 意味 |
|---|---|---|---|
| `id` | Integer |  | 請求書ID |
| `issue_date` | Date | ○ | 発行日 (請求日) |
| `payment_due_on` | Date | ○ | お支払い期限 |
| `archived_at` | DateTime |  | 処理済みに移動した日時 |
| `trashed_at` | DateTime |  | ごみ箱に移動した日時 |
| `invoice_number` | String | ○ | 請求書番号 |
| `invoice_status` | Integer |  | 請求ステータス (0 / 1。更新で書ける) |
| `payment_status` | Integer |  | 入金ステータス (0 / 1。更新で書ける) |
| `invoice_payment_history_last_paid_on` | Date |  | 最新の入金日 (入金済にするときだけ更新で書ける) |
| `issued` | Bool |  | 発行済かどうか |
| `user_id` | Integer |  | ユーザID |
| `recipient_name` | String |  | 取引先名 |
| `recipient_title` | String |  | 取引先敬称 |
| `recipient_notes` | String |  | 担当者 |
| `subject` | String | ○ | 件名 |
| `body_sender_name1` | String | ○ | 自社名1 |
| `body_sender_name2` | String | ○ | 自社名2 |
| `body_sender_name3` | String | ○ | 自社名3 |
| `body_sender_zip_code` | String | ○ | 自社郵便番号 |
| `body_sender_address1` | String | ○ | 自社住所1 |
| `body_sender_address2` | String | ○ | 自社住所2 |
| `body_sender_address3` | String | ○ | 自社住所3 |
| `body_sender_tel` | String | ○ | 自社TEL |
| `body_sender_fax` | String | ○ | 自社FAX |
| `body_sender_email` | String | ○ | 自社Email |
| `body_sender_registration_number` | String | ○ | 登録番号 |
| `body_recipient_zip_code` | String |  | 取引先郵便番号 |
| `body_recipient_address1` | String |  | 取引先住所1 |
| `body_recipient_address2` | String |  | 取引先住所2 |
| `body_recipient_name1` | String |  | 取引先名1 |
| `body_recipient_name2` | String |  | 取引先名2 |
| `body_recipient_name3` | String |  | 取引先名3 |
| `body_recipient_name4` | String |  | 取引先名4 |
| `body_recipient_title` | String |  | 取引先敬称 |
| `body_notes` | String | ○ | 備考 |
| `body_private_sender_memo` | String |  | 社内メモ |
| `body_tax_option` | String | ○ | 消費税設定 (INCLUDE: 税込表示, EXCLUDE: 税別表示, EXEMPT: 税込表示(免税)) |
| `body_tax_rounding_policy` | String | ○ | 消費税端数処理 (CEIL: 切り上げ, FLOOR: 切り捨て, ROUND: 四捨五入) |
| `body_withholding_tax_type` | String | ○ | 源泉徴収税設定 (None: なし, JapaneseStandard: あり(復興税なし), JapaneseStandardWithReconstructionTax: あり(復興税あり)) |
| `body_amount_of_withholding_tax` | Decimal |  | 源泉徴収税額 |
| `body_total_amount` | Decimal |  | 小計 |
| `body_tax` | Decimal |  | 消費税 |
| `body_total_amount_including_tax` | Decimal |  | 合計 |
| `body_bank_accounts` | Json | ○ | 振込先 (JSON の配列。[{"detail": "..."}]) |
| `items` | Json | ○ | 明細 (JSON の配列) |
| `contact_id` | Integer | ○ | 送り先ID (送り先の id) |
| `lock_version` | Integer |  | 楽観ロックバージョン |
| `created_at` | DateTime |  | 作成日 |
| `updated_at` | DateTime |  | 更新日 |

### `estimates` (見積書)
| 列 (`DbColumn`) | 種類 | 作成で書ける | 意味 |
|---|---|---|---|
| `id` | Integer |  | 見積書ID |
| `issue_date` | Date | ○ | 発行日 |
| `expire_date` | Date | ○ | 有効期限 |
| `archived_at` | DateTime |  | 処理済みに移動した日時 |
| `trashed_at` | DateTime |  | ごみ箱に移動した日時 |
| `estimate_number` | String | ○ | 見積書番号 |
| `estimate_status` | Integer |  | 発行ステータス (0 / 1) |
| `payment_status` | Integer |  | 受注ステータス (0 / 1) |
| `issued` | Bool |  | 発行済かどうか |
| `user_id` | Integer |  | ユーザID |
| `recipient_name` | String |  | 取引先名 |
| `recipient_title` | String |  | 取引先敬称 |
| `recipient_notes` | String |  | 担当者 |
| `subject` | String | ○ | 件名 |
| `body_sender_name1` | String | ○ | 自社名1 |
| `body_sender_name2` | String | ○ | 自社名2 |
| `body_sender_name3` | String | ○ | 自社名3 |
| `body_sender_zip_code` | String | ○ | 自社郵便番号 |
| `body_sender_address1` | String | ○ | 自社住所1 |
| `body_sender_address2` | String | ○ | 自社住所2 |
| `body_sender_address3` | String | ○ | 自社住所3 |
| `body_sender_tel` | String | ○ | 自社TEL |
| `body_sender_fax` | String | ○ | 自社FAX |
| `body_sender_email` | String | ○ | 自社Email |
| `body_sender_registration_number` | String | ○ | 登録番号 |
| `body_recipient_zip_code` | String |  | 取引先郵便番号 |
| `body_recipient_address1` | String |  | 取引先住所1 |
| `body_recipient_address2` | String |  | 取引先住所2 |
| `body_recipient_name1` | String |  | 取引先名1 |
| `body_recipient_name2` | String |  | 取引先名2 |
| `body_recipient_name3` | String |  | 取引先名3 |
| `body_recipient_name4` | String |  | 取引先名4 |
| `body_recipient_title` | String |  | 取引先敬称 |
| `body_notes` | String | ○ | 備考 |
| `body_private_sender_memo` | String |  | 社内メモ |
| `body_tax_option` | String | ○ | 消費税設定 (INCLUDE: 税込表示, EXCLUDE: 税別表示, EXEMPT: 税込表示(免税)) |
| `body_tax_rounding_policy` | String | ○ | 消費税端数処理 (CEIL: 切り上げ, FLOOR: 切り捨て, ROUND: 四捨五入) |
| `body_total_amount` | Decimal |  | 小計 |
| `body_tax` | Decimal |  | 消費税 |
| `body_total_amount_including_tax` | Decimal |  | 合計 |
| `items` | Json | ○ | 明細 (JSON の配列) |
| `contact_id` | Integer | ○ | 送り先ID (送り先の id) |
| `lock_version` | Integer |  | 楽観ロックバージョン |
| `created_at` | DateTime |  | 作成日 |
| `updated_at` | DateTime |  | 更新日 |

### `delivery_slips` (納品書)
| 列 (`DbColumn`) | 種類 | 作成で書ける | 意味 |
|---|---|---|---|
| `id` | Integer |  | 納品書ID |
| `issue_date` | Date | ○ | 発行日 |
| `delivery_date` | Date | ○ | 納品日 |
| `archived_at` | DateTime |  | 処理済みに移動した日時 |
| `trashed_at` | DateTime |  | ごみ箱に移動した日時 |
| `delivery_slip_number` | String | ○ | 納品書番号 |
| `delivery_slip_status` | Integer |  | 発行ステータス (0 / 1) |
| `payment_status` | Integer |  | 納品ステータス (0 / 1) |
| `issued` | Bool |  | 発行済かどうか |
| `user_id` | Integer |  | ユーザID |
| `recipient_name` | String |  | 取引先名 |
| `recipient_title` | String |  | 取引先敬称 |
| `recipient_notes` | String |  | 担当者 |
| `subject` | String | ○ | 件名 |
| `body_sender_name1` | String | ○ | 自社名1 |
| `body_sender_name2` | String | ○ | 自社名2 |
| `body_sender_name3` | String | ○ | 自社名3 |
| `body_sender_zip_code` | String | ○ | 自社郵便番号 |
| `body_sender_address1` | String | ○ | 自社住所1 |
| `body_sender_address2` | String | ○ | 自社住所2 |
| `body_sender_address3` | String | ○ | 自社住所3 |
| `body_sender_tel` | String | ○ | 自社TEL |
| `body_sender_fax` | String | ○ | 自社FAX |
| `body_sender_email` | String | ○ | 自社Email |
| `body_sender_registration_number` | String | ○ | 登録番号 |
| `body_recipient_zip_code` | String |  | 取引先郵便番号 |
| `body_recipient_address1` | String |  | 取引先住所1 |
| `body_recipient_address2` | String |  | 取引先住所2 |
| `body_recipient_name1` | String |  | 取引先名1 |
| `body_recipient_name2` | String |  | 取引先名2 |
| `body_recipient_name3` | String |  | 取引先名3 |
| `body_recipient_name4` | String |  | 取引先名4 |
| `body_recipient_title` | String |  | 取引先敬称 |
| `body_notes` | String | ○ | 備考 |
| `body_private_sender_memo` | String |  | 社内メモ |
| `body_tax_option` | String | ○ | 消費税設定 (INCLUDE: 税込表示, EXCLUDE: 税別表示, EXEMPT: 税込表示(免税), NONENTRY: 税別表示(請求時に計算)) |
| `body_tax_rounding_policy` | String | ○ | 消費税端数処理 (CEIL: 切り上げ, FLOOR: 切り捨て, ROUND: 四捨五入) |
| `body_total_amount` | Decimal |  | 小計 |
| `body_tax` | Decimal |  | 消費税 |
| `body_total_amount_including_tax` | Decimal |  | 合計 |
| `items` | Json | ○ | 明細 (JSON の配列) |
| `contact_id` | Integer | ○ | 送り先ID (送り先の id) |
| `lock_version` | Integer |  | 楽観ロックバージョン |
| `created_at` | DateTime |  | 作成日 |
| `updated_at` | DateTime |  | 更新日 |

### `invoice_items` (請求書の明細。読み取り専用)
| 列 (`DbColumn`) | 種類 | 作成で書ける | 意味 |
|---|---|---|---|
| `id` | String |  | 明細のID (「請求書ID:順番」の文字。例 123:1) |
| `invoice_id` | Integer |  | 請求書ID (invoices の id) |
| `line_number` | Integer |  | 明細の順番 (1 から) |
| `transaction_date` | Date |  | 納品日 |
| `name` | String |  | 品目 |
| `unit_price` | Decimal |  | 単価 |
| `quantity` | Decimal |  | 数量 |
| `price` | Decimal |  | 金額 |
| `unit_name` | String |  | 単位 |
| `tax_type` | String |  | 消費税区分 (STANDARD_TAX_10: 10%, REDUCED_TAX_8: 軽減8%, STANDARD_TAX_8: 8%, STANDARD_TAX_5: 5%, EXEMPTED_TAX: 対象外) |
| `excluding_withholding_tax` | Bool |  | 源泉徴収税フラグ |

### `estimate_items` (見積書の明細。読み取り専用)
| 列 (`DbColumn`) | 種類 | 作成で書ける | 意味 |
|---|---|---|---|
| `id` | String |  | 明細のID (「見積書ID:順番」の文字。例 123:1) |
| `estimate_id` | Integer |  | 見積書ID (estimates の id) |
| `line_number` | Integer |  | 明細の順番 (1 から) |
| `name` | String |  | 品目 |
| `unit_price` | Decimal |  | 単価 |
| `quantity` | Decimal |  | 数量 |
| `price` | Decimal |  | 金額 |
| `unit_name` | String |  | 単位 |
| `tax_type` | String |  | 消費税区分 (STANDARD_TAX_10: 10%, REDUCED_TAX_8: 軽減8%, STANDARD_TAX_8: 8%, STANDARD_TAX_5: 5%, EXEMPTED_TAX: 対象外) |

### `delivery_slip_items` (納品書の明細。読み取り専用)
| 列 (`DbColumn`) | 種類 | 作成で書ける | 意味 |
|---|---|---|---|
| `id` | String |  | 明細のID (「納品書ID:順番」の文字。例 123:1) |
| `delivery_slip_id` | Integer |  | 納品書ID (delivery_slips の id) |
| `line_number` | Integer |  | 明細の順番 (1 から) |
| `name` | String |  | 品目 |
| `unit_price` | Decimal |  | 単価 |
| `quantity` | Decimal |  | 数量 |
| `price` | Decimal |  | 金額 |
| `unit_name` | String |  | 単位 |
| `tax_type` | String |  | 消費税区分 (STANDARD_TAX_10: 10%, REDUCED_TAX_8: 軽減8%, STANDARD_TAX_8: 8%, STANDARD_TAX_5: 5%, EXEMPTED_TAX: 対象外) |
