-- データソース Main (SQLite) の表: ログインするユーザー・一時ファイルと、弥生販売・弥生会計 Next のファイルの取込と出力のための表。Misoca のデータはここに置かない
-- 初期ユーザー: admin / admin (管理者。Misoca の書類を読み書きでき、Misoca の認可をする)、sales / sales (営業。Misoca の書類は読めない)
-- 名前・会社・コードはすべて作り物
CREATE TABLE app_users (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    user_name TEXT NOT NULL UNIQUE,
    name TEXT,
    email TEXT,
    role TEXT NOT NULL,
    hash TEXT NOT NULL,
    salt TEXT NOT NULL,
    session_stamp TEXT
);

CREATE TABLE temporary_files (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    guid TEXT NOT NULL,
    created_date_time TEXT NULL
);

-- 弥生販売のファイルの取込 (1 行が取り込んだファイル 1 つ)
CREATE TABLE hanbai_imports (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    kind TEXT NOT NULL,
    file_name TEXT,
    file_size NUMERIC,
    file_guid TEXT,
    status TEXT,
    record_count NUMERIC,
    total_amount NUMERIC,
    message TEXT,
    imported_at TEXT,
    content_hash TEXT,
    version INTEGER NOT NULL DEFAULT 0
);

-- 同じ内容のファイル (種類とハッシュ) の取り込み済みは 1 つだけ (同時に取り込んでも二度目は一意制約で落ちる)
CREATE UNIQUE INDEX ux_hanbai_imports_done ON hanbai_imports (kind, content_hash) WHERE status = '取込済';

CREATE TABLE hanbai_customers (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    code TEXT,
    name TEXT,
    kana TEXT,
    postal_code TEXT,
    address1 TEXT,
    address2 TEXT,
    tel TEXT,
    import_id INTEGER
);

CREATE TABLE hanbai_products (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    code TEXT,
    name TEXT,
    kana TEXT,
    model_number TEXT,
    unit TEXT,
    tax_category NUMERIC,
    import_id INTEGER
);

-- 受注明細・売上明細 (kind が 受注 / 売上。1 行が明細 1 行)
CREATE TABLE hanbai_slip_lines (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    kind TEXT NOT NULL,
    slip_date TEXT,
    slip_number TEXT,
    customer_code TEXT,
    customer_name TEXT,
    line_no NUMERIC,
    product_code TEXT,
    product_name TEXT,
    tax_category NUMERIC,
    unit TEXT,
    quantity NUMERIC,
    unit_price NUMERIC,
    amount NUMERIC,
    delivery_due_date TEXT,
    import_id INTEGER,
    slip_seq NUMERIC -- 取り込んだファイルの中の伝票の通し番号 (1 から。伝票の境目が決まらない売上は空)
);

-- Elaphos で入力する受注 (弥生販売の受注の取込ファイルにする)
CREATE TABLE sales_orders (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    slip_number TEXT NOT NULL,
    slip_date TEXT NOT NULL,
    customer_code TEXT NOT NULL,
    customer_name TEXT,
    delivery_due_date TEXT,
    note TEXT
);

CREATE TABLE sales_order_lines (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    order_id INTEGER NOT NULL,
    line_no NUMERIC,
    product_code TEXT,
    product_name TEXT,
    tax_category NUMERIC,
    unit TEXT,
    quantity NUMERIC,
    unit_price NUMERIC,
    amount NUMERIC
);

-- 弥生販売の課税区分 → 弥生会計 Next の勘定科目・税区分 (仕訳のファイルを作るときの対応)
CREATE TABLE kaikei_mappings (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    tax_category NUMERIC NOT NULL,
    debit_account TEXT NOT NULL,
    debit_tax_category TEXT NOT NULL,
    credit_account TEXT NOT NULL,
    credit_tax_category TEXT NOT NULL,
    note TEXT
);

-- 弥生へ渡すファイルの作成 (1 行が作ったファイル 1 つ)
CREATE TABLE file_exports (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    kind TEXT NOT NULL,
    date_from TEXT,
    date_to TEXT,
    status TEXT,
    record_count NUMERIC,
    total_amount NUMERIC,
    message TEXT,
    exported_at TEXT,
    content_hash TEXT
);

INSERT INTO app_users (id, user_name, name, email, role, hash, salt) VALUES
(1, 'admin', '管理者', NULL, '管理者', 'pUNVPHEWYngAim7aUFjf6kWtIROxrpzJPprcipyPujw=', 'CPYn8K+ecURogSHP5KTZ04lEbiAjZoq9wvwk5aIAQQg='),
(2, 'sales', '営業 花子', 'sales@example.com', '営業', 'VtEgEyzY0tB+S6XGveKW1gj+2OkEHkPuqsXEnVjr7PY=', 'AQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0eHyA=');

INSERT INTO sales_orders (id, slip_number, slip_date, customer_code, customer_name, delivery_due_date, note) VALUES
(1, '101', '2026-12-01', '0001', 'サンプル商店', '2026-12-10', NULL);

INSERT INTO sales_order_lines (id, order_id, line_no, product_code, product_name, tax_category, unit, quantity, unit_price, amount) VALUES
(1, 1, 1, 'A-001', 'テスト用部品A', 13, '個', 2, 500, 1000),
(2, 1, 2, 'B-002', 'テスト用部品B', 13, '箱', 1, 3000, 3000);

INSERT INTO kaikei_mappings (id, tax_category, debit_account, debit_tax_category, credit_account, credit_tax_category, note) VALUES
(1, 13, '売掛金', '対象外', '売上高', '課税売上 10%', '見本の値 (事業所の設定に合わせて直す)');
