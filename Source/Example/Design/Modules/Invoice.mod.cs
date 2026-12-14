//新規: 明細を付けて作る (請求・入金の状態は作った後に変える)
//作成の後: Misoca で変えられるのは請求・入金の状態と入金日だけなので、ほかは表示するだけにする
void DetailLayoutDesign_OnAfterInitialization()
{
    if (this.IsNewData)
    {
        InvoiceStatus.IsViewOnly = true;
        PaymentStatus.IsViewOnly = true;
        LastPaidOn.IsViewOnly = true;
        PdfLink.IsVisible = false;
        TrashButton.IsVisible = false;
        return;
    }
    InvoiceNumber.IsViewOnly = true;
    IssueDate.IsViewOnly = true;
    PaymentDueOn.IsViewOnly = true;
    Contact.IsViewOnly = true;
    Subject.IsViewOnly = true;
    Notes.IsViewOnly = true;
    Items.IsViewOnly = true;
    PdfLink.SetUrl("api/yayoi/misoca/invoices/" + Id.Value + "/pdf");
}

//削除は Misoca のごみ箱へ移す (Misoca の画面からは戻せる)
void TrashButton_OnClick()
{
    if (MessageBox.Show("この請求書を Misoca のごみ箱へ移します。よろしいですか?", "OK", "キャンセル") != "OK") return;
    if (this.Delete()) NavigationService.NavigateTo(NavigationService.GetModuleUrl("Invoice"));
}
