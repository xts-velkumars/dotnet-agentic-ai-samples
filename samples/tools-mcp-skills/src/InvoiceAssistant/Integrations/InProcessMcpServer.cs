using System.IO.Pipelines;
using System.Reflection;
using InvoiceAssistant.Billing;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace InvoiceAssistant.Integrations;

/// <summary>
/// Runs the billing MCP server in this process over in-memory pipes, so the sample
/// needs no network or sign-in. In production the agent connects to a remote server
/// with HttpClientTransport instead, such as the server from the previous article.
/// </summary>
public sealed class InProcessMcpServer : IAsyncDisposable
{
    private readonly McpServer _server;
    private readonly Task _serverRun;
    private readonly CancellationTokenSource _stop;

    public McpClient Client { get; }

    private InProcessMcpServer(McpServer server, Task serverRun, CancellationTokenSource stop, McpClient client)
    {
        _server = server;
        _serverRun = serverRun;
        _stop = stop;
        Client = client;
    }

    public static async Task<InProcessMcpServer> StartAsync(BillingLedger ledger, CancellationToken ct = default)
    {
        var target = new BillingMcpTools(ledger);
        var tools = typeof(BillingMcpTools)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is not null)
            .Select(m => McpServerTool.Create(m, target));

        var options = new McpServerOptions
        {
            ServerInfo = new() { Name = "billing", Version = "1.0.0" },
            ToolCollection = [.. tools],
        };

        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var server = McpServer.Create(
            new StreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream()),
            options);

        var stop = new CancellationTokenSource();
        var run = server.RunAsync(stop.Token);

        var client = await McpClient.CreateAsync(
            new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream()),
            cancellationToken: ct);

        return new InProcessMcpServer(server, run, stop, client);
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await _stop.CancelAsync();
        try { await _serverRun; } catch (OperationCanceledException) { }
        await _server.DisposeAsync();
        _stop.Dispose();
    }
}
