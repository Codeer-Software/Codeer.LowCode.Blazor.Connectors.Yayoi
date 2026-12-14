# Misoca ｜ 無料アカウントでAPI照会とテスト請求書を確認する

1. [Misocaの料金・登録](https://www.yayoi-kk.co.jp/seikyusho/price/) で「無料プラン」の「登録して試す」を選ぶ。無料プランの請求書作成上限は月10枚。初年度無料の有償プランには別の更新条件がある。検証専用の事業者・弥生IDを使う。一般公開の専用サンドボックスは今回確認できていない。公式APIが前提として挙げるのはMisocaのアカウント。無料アカウントでの一連の動作は実機確認項目とする。
2. Misoca画面で架空の「CLBテスト商事」および送り先「テスト部署」を登録し、既知の請求書を1件作る。郵送・メール・デジタルインボイス送信を行わず、会計自動送信も検証ではオフにする。
3. ログイン中に [アプリケーション登録](https://app.misoca.jp/oauth2/applications) →「新しいアプリケーション」。名前を `CLB Misoca Test`、コールバックURLを開発ホストが受けられるURLに設定。Postmanを使う場合はOAuth設定に表示されるコールバックと完全一致させる。アプリID・シークレットをサーバー側の検証用設定に保存。[弥生のAPI設定手順](https://doc.misoca.jp/)
4. OAuth 2.0のAuthorization Codeを選択。認可URLは `https://app.misoca.jp/oauth2/authorize`、アクセストークンURLは `https://app.misoca.jp/oauth2/token`。Client ID／Secret／Redirect URIを設定し、まずscope `read` で本人が同意する。本実装はstateとコールバックを照合。トークンをPowerShellのローカル環境変数 `MISOCA_ACCESS_TOKEN` へセットする。
5. 次のPowerShell 7例で認証ユーザー・送り先・既知の請求書を照合する。送り先IDと取引先グループIDを区別する。

```powershell
$api = 'https://app.misoca.jp/api/v3'
$auth = @{ Authorization = "Bearer $env:MISOCA_ACCESS_TOKEN" }
$who = Invoke-RestMethod -Uri "$api/user/me" -Headers $auth
$who | Select-Object id
Invoke-RestMethod -Uri "$api/contacts" -Headers $auth | ConvertTo-Json -Depth 4
Invoke-RestMethod -Uri "$api/invoices?type=untrashed&per_page=1" -Headers $auth | ConvertTo-Json -Depth 4
```

6. **作成を試すときだけ** `write` スコープで再認可する。認証ユーザーIDと検証送り先を確認し、`MISOCA_EXPECTED_USER_ID` と `MISOCA_TEST_CONTACT_ID` を設定する。以下は検証事業者に請求書を実際に1件作る操作。成功済みまたは結果不明の要求をそのまま繰り返さない。

```powershell
$auth = @{ Authorization = "Bearer $env:MISOCA_ACCESS_TOKEN" }
$who = Invoke-RestMethod -Uri "$api/user/me" -Headers $auth
if (!$env:MISOCA_EXPECTED_USER_ID -or "$($who.id)" -ne $env:MISOCA_EXPECTED_USER_ID) { throw '検証ユーザーが一致しません' }
$id = [int]$env:MISOCA_TEST_CONTACT_ID
if ($id -le 0) { throw '検証送り先IDが必要です' }
$payload = @{
    issue_date = (Get-Date -Format 'yyyy-MM-dd')
    contact_id = $id
    subject = 'CLB-TEST-001'
    items = @(@{ name='検証品'; quantity=2; unit_price=1000; tax_type='STANDARD_TAX_10' })
} | ConvertTo-Json -Depth 6
$r = Invoke-RestMethod -Method Post -Uri "$api/invoice" -Headers $auth -ContentType 'application/json; charset=utf-8' -Body $payload
if (!$r.id) { throw '作成結果をMisoca画面で照合してください' }
Invoke-RestMethod -Uri "$api/invoice/$($r.id)" -Headers $auth | Select-Object id, subject, contact_id
Invoke-WebRequest -Uri "$api/invoice/$($r.id)/pdf" -Headers $auth -OutFile 'CLB-Misoca-Test.pdf'
```

7. Misocaの請求書一覧・作成したPDFを開き、送り先、数量2、単価1,000、税率・税額、合計、請求ステータスを照合する。CLB実装後はCLB受注を起点に別の一意な件名で同じ確認を行い、二重クリックで請求書が増えないことも確かめる。検証用のID、日付、HTTP結果・公開版を記録し、検証後は連携解除またはトークンを破棄する。

[API仕様](Misoca-API.md) ／ [設計](Misoca-Design.md)
