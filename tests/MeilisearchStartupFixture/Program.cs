using System.Net;
using System.Net.Sockets;

string database = args[Array.IndexOf(args, "--db-path") + 1];
if (Path.GetFileName(database) == "retry")
{
    string marker = Path.Combine(database, "first-attempt");
    if (!File.Exists(marker))
    {
        File.WriteAllText(marker, "");
        return 1;
    }
}
else if (Path.GetFileName(database) == "exit")
{
    return 1;
}
else if (Path.GetFileName(database) == "exit-on-signal")
{
    while (!File.Exists(Path.Combine(database, "exit")))
        await Task.Delay(25);
    return 1;
}

var address = IPEndPoint.Parse(args[Array.IndexOf(args, "--http-addr") + 1]);
var listener = new TcpListener(address);
listener.Start();
while (true)
{
    using TcpClient client = await listener.AcceptTcpClientAsync();
    using NetworkStream stream = client.GetStream();
    using var reader = new StreamReader(stream);
    while (await reader.ReadLineAsync() is { Length: > 0 }) { }
    Console.WriteLine("Health request received.");
    if (Path.GetFileName(database) == "stall")
    {
        // Hold the connection open until Lantern cancels the request.
        stream.ReadByte();
    }
    else
        await stream.WriteAsync("HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Length: 0\r\n\r\n"u8.ToArray());
}
