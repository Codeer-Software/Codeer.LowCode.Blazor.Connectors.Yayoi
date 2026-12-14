void DetailLayoutDesign_OnAfterInitialization()
{
    UpdateDownloadLink();
}

//保存してから、サーバーでファイルを作って検査する (結果はこのレコードの状態と結果の欄に入る)
void PrepareButton_OnClick()
{
    if (this.Submit() == false) return;
    var args = new JsonObject();
    args.Id = Id.Value;
    WebApiService.Post("api/yayoi/export/prepare", args);
    this.Reload();
    UpdateDownloadLink();
}

//作成済みのときだけダウンロードできる (ダウンロードのときにサーバーが作り直し、作成のときと同じ中身かを確かめる)
void UpdateDownloadLink()
{
    DownloadLink.IsVisible = Status.Value == "作成済";
    if (!this.IsNewData) DownloadLink.SetUrl("api/yayoi/export/" + Id.Value + "/download");
}
