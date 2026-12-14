//Misoca の公開の API には更新が無いので、作った後は表示するだけにする (作成だけできる)
void DetailLayoutDesign_OnAfterInitialization()
{
    if (this.IsNewData) return;
    RecipientName.IsViewOnly = true;
    RecipientRuby.IsViewOnly = true;
    RecipientTitle.IsViewOnly = true;
    SubmitButton.IsVisible = false;
}
