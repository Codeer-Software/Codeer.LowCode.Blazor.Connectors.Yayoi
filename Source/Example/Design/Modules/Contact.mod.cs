//Misoca の公開の API には更新が無いので、作った後は表示するだけにする (作成だけできる)
void DetailLayoutDesign_OnAfterInitialization()
{
    if (this.IsNewData) return;
    ContactGroup.IsViewOnly = true;
    RecipientCode.IsViewOnly = true;
    RecipientName.IsViewOnly = true;
    RecipientTitle.IsViewOnly = true;
    RecipientNotes.IsViewOnly = true;
    MailAddress.IsViewOnly = true;
    TelNo.IsViewOnly = true;
    ZipCode.IsViewOnly = true;
    Address1.IsViewOnly = true;
    Address2.IsViewOnly = true;
    SubmitButton.IsVisible = false;
}
