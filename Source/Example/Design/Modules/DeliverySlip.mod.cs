//新規: 明細を付けて作る。作成の後: Misoca に更新が無いので表示するだけにし、PDF を開けるようにする
void DetailLayoutDesign_OnAfterInitialization()
{
    if (this.IsNewData)
    {
        PdfLink.IsVisible = false;
        return;
    }
    DeliverySlipNumber.IsViewOnly = true;
    IssueDate.IsViewOnly = true;
    DeliveryDate.IsViewOnly = true;
    Contact.IsViewOnly = true;
    Subject.IsViewOnly = true;
    Notes.IsViewOnly = true;
    Items.IsViewOnly = true;
    SubmitButton.IsVisible = false;
    PdfLink.SetUrl("api/yayoi/misoca/delivery_slips/" + Id.Value + "/pdf");
}
