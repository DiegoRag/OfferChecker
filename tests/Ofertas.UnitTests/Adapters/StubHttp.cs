using System.Net;
using System.Text;

namespace Ofertas.UnitTests.Adapters;

/// <summary>Responde com uma fila de respostas prontas e guarda as requisições para asserção.</summary>
internal sealed class StubHandler : HttpMessageHandler
{
    private readonly Queue<(HttpStatusCode Status, string Body)> _responses = new();
    public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

    public StubHandler Respond(HttpStatusCode status, string body)
    {
        _responses.Enqueue((status, body));
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        Requests.Add((request, body));
        var (status, content) = _responses.Count > 0 ? _responses.Dequeue() : (HttpStatusCode.OK, """{"ok":true,"result":true}""");
        return new HttpResponseMessage(status) { Content = new StringContent(content, Encoding.UTF8, "application/json") };
    }
}

internal static class Fixture
{
    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
}
