using System.Net;
using YuWangCloudSync.Net;

var server = new FakeServer();
using var client = new YuWangClient("https://example.invalid", "test", "", httpHandler: server);
foreach (var page in new[] { "", "  ", "请输入登录名", new string('x', 333) })
{
    server.Page = page;
    if (await client.CheckSessionAsync()) throw new Exception("Invalid root accepted");
}
var prompts = 0;
client.RecoverSessionAsync = () =>
{
    prompts++;
    server.Page = "showDisk('42','Test')";
    return Task.FromResult(true);
};
var tree = await client.FetchDiskTreeAsync(7);
if (prompts != 1 || tree.Single().Id != 42) throw new Exception("Tree recovery failed");
server.Page = "<input type='hidden' name='diskid' value='42'><input type='hidden' name='folderid' value='0'>";
var folder = await client.ListFolderWithoutPermissionProbeAsync(42, 0);
if (!folder.IsValidPage || folder.Items.Count != 0 || prompts != 1) throw new Exception("Empty folder prompted");
server.Status = HttpStatusCode.ServiceUnavailable;
try { await client.FetchDiskTreeAsync(0); throw new Exception("HTTP failure accepted"); }
catch (HttpRequestException) when (prompts == 1) { }
Console.WriteLine("Session recovery checks passed");

sealed class FakeServer : HttpMessageHandler
{
    public string Page = "";
    public HttpStatusCode Status = HttpStatusCode.OK;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Page) });
}
