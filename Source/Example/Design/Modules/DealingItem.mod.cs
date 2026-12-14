//Misoca の公開の API には更新が無いので、作った後は表示するだけにする (作成だけできる)
void DetailLayoutDesign_OnAfterInitialization()
{
    if (this.IsNewData) return;
    Name.IsViewOnly = true;
    UnitPrice.IsViewOnly = true;
    UnitName.IsViewOnly = true;
    TaxType.IsViewOnly = true;
    SubmitButton.IsVisible = false;
}
