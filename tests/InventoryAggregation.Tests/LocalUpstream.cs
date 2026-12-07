using System.Net;
using System.Net.Sockets;
using System.Text;

namespace InventoryAggregation.Tests;

/// <summary>
/// A real HTTP upstream bound to a free loopback port, serving one short page of two records.
/// Keeps the end-to-end test honest: real sockets, real JSON — no fakes above the HTTP boundary.
/// </summary>
internal sealed class LocalUpstream : IDisposable
{
    private readonly HttpListener _listener;

    /// <summary>The loopback port this upstream is serving on.</summary>
    public int Port { get; }

    /// <summary>Starts an upstream that serves one short page (two records) on a free loopback port.</summary>
    public static LocalUpstream Start()
    {
        // Grab a free port. The window between releasing it and binding is tiny; this is a test.
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();

        var json = """
            {"records":[
             {"id":1001,"name":"Widget","category":"Electronics","price":9.5,"quantity":2},
             {"id":1002,"name":"Gadget","category":"  home & kitchen ","price":4,"quantity":3}],
             "page":1,"pageSize":5,"totalPages":1,"totalRecords":2}
            """;
        var buffer = Encoding.UTF8.GetBytes(json);

        _ = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await listener.GetContextAsync();
                }
                catch (Exception)
                {
                    break; // the listener was stopped — exit quietly
                }

                context.Response.ContentType = "application/json";
                context.Response.ContentLength64 = buffer.Length;
                await context.Response.OutputStream.WriteAsync(buffer.AsMemory());
                context.Response.Close();
            }
        });

        return new LocalUpstream(listener, port);
    }

    private LocalUpstream(HttpListener listener, int port)
    {
        _listener = listener;
        Port = port;
    }

    public void Dispose()
    {
        _listener.Stop();
        _listener.Close();
    }
}