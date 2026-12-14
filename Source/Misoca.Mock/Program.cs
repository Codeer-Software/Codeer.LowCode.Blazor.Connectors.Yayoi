using Misoca.Mock;
using System.Text.Json;

//Misoca API v3 のモック (公開の Swagger の読みで作ったもの。実物の代わりではない)。
//  dotnet run --project Source/Misoca.Mock [-- --urls http://localhost:5094] [--data <mock-data.json>]
//接続文字列の例: Provider=Misoca;BaseUrl=http://localhost:5094;AccessToken=mock-access-token
var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
if (string.IsNullOrEmpty(builder.Configuration["urls"])) builder.WebHost.UseUrls("http://localhost:5094");

var dataPath = builder.Configuration["data"];
dataPath = string.IsNullOrEmpty(dataPath) ? Path.Combine(AppContext.BaseDirectory, "mock-data.json") : Path.GetFullPath(dataPath);
MockMisoca mock;
try
{
    mock = MockMisoca.FromFile(dataPath);
}
catch (Exception e) when (e is InvalidDataException || e is JsonException || e is IOException || e is InvalidOperationException)
{
    Console.Error.WriteLine($"データのファイルを読めません ({dataPath}): {e.Message}");
    return 1;
}

var app = builder.Build();
app.MapMockMisoca(mock);
app.Lifetime.ApplicationStarted.Register(() =>
{
    var url = app.Urls.FirstOrDefault(e => e.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) ?? app.Urls.FirstOrDefault() ?? "http://localhost:5094";
    var uri = new UriBuilder(url);
    if (uri.Host is "0.0.0.0" or "[::]" or "::" or "+" or "*") uri.Host = "localhost";
    var host = uri.Uri.GetLeftPart(UriPartial.Authority);
    Console.WriteLine();
    Console.WriteLine($"Misoca API v3 のモックを起動しました: {host}{MockMisoca.ApiPath}/");
    Console.WriteLine("データ: " + dataPath);
    Console.WriteLine($"接続文字列の例: Provider=Misoca;BaseUrl={host};AccessToken=mock-access-token");
    foreach (var client in mock.Clients) Console.WriteLine($"アプリケーション: ClientId={client.ClientId} ClientSecret={client.ClientSecret}");
    Console.WriteLine();
    foreach (var table in MockMisoca.TableNames) Console.WriteLine($"  {table}: {mock.Rows(table).Count} 件");
    Console.WriteLine();
});
app.Run();
return 0;

public partial class Program { }
