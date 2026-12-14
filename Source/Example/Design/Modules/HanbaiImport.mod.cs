void DetailLayoutDesign_OnAfterInitialization()
{
    UpdateView();
}

//保存してから、サーバーで検査して取り込む (結果はこのレコードの状態と結果の欄に入る)
void ImportButton_OnClick()
{
    if (this.Submit() == false) return;
    var args = new JsonObject();
    args.Id = Id.Value;
    WebApiService.Post("api/yayoi/hanbai/import", args);
    this.Reload();
    UpdateView();
}

//取り込み済みのレコードはファイルと種類を変えられない
void UpdateView()
{
    var done = Status.Value == "取込済";
    ImportButton.IsVisible = !done;
    Kind.IsViewOnly = done;
    File.IsViewOnly = done;
}
