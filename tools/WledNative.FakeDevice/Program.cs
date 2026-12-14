using WledNative.FakeDevice;

// Usage: dotnet run --project tools/WledNative.FakeDevice -- [port] [name] [ledCount]
var port = args.Length > 0 && int.TryParse(args[0], out var p) ? p : 8080;
var name = args.Length > 1 ? args[1] : "Fake WLED";
var leds = args.Length > 2 && int.TryParse(args[2], out var l) ? l : 60;
await using var server = await FakeWledServer.StartAsync(port, name, leds);
Console.WriteLine($"Fake WLED '{name}' with {leds} LEDs listening on {server.Url}  (Ctrl+C to stop)");
var done = new TaskCompletionSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; done.TrySetResult(); };
await done.Task;
