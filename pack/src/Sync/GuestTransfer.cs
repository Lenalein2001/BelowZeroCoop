using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using LiteNetLib;
using LiteNetLib.Utils;

namespace BelowZeroMods;

internal static class GuestTransfer
{
    private const string LibraryHash = "572B27C5CBDE98493868C9A80164F0230F77259964677260820F9ECDEE7913B4";
    private const int Header = 26, Chunk = 32768, Limit = 64 * 1024 * 1024;
    private static Assembly library;

    internal static byte[] Receive(string mpDir, string address, byte[] expected)
    {
        if (expected == null || expected.Length != 32)
            throw new InvalidDataException("Enter the full SHA-256 from the host.");
        var parts = (address ?? "").Trim().Split(':');
        int port = 666;
        if (parts.Length > 2 || parts[0].Length == 0 ||
            (parts.Length == 2 && (!int.TryParse(parts[1], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out port) || port < 1 || port > 65535)))
            throw new ArgumentException("Enter a host name or IPv4 address with an optional port from 1 to 65535.");

        string path = Path.Combine(mpDir, "Dependencies", "LiteNetLib.dll");
        ModSet.Plain(path);
        byte[] bytes = File.ReadAllBytes(path);
        if (ModSet.Hex(ModSet.Hash(bytes)) != LibraryHash)
            throw new InvalidDataException("Check your BZ MP 3.0.5 installation. LiteNetLib.dll has a different hash.");
        lock (typeof(GuestTransfer))
        {
            if (AppDomain.CurrentDomain.GetAssemblies().Any(a => a != library &&
                string.Equals(a.GetName().Name, "LiteNetLib", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Another copy of LiteNetLib is already loaded.");
            library ??= Assembly.Load(bytes);
        }

        var lookup = Dns.GetHostAddressesAsync(parts[0]);
        if (!lookup.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Host lookup timed out.");
        var ip = lookup.Result.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
        if (ip == null) throw new IOException("The host needs an IPv4 address.");
        Assembly Resolve(object sender, ResolveEventArgs args) => args.Name == library.FullName ? library : null;
        AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        try { return Download(new IPEndPoint(ip, port), (byte[])expected.Clone()); }
        finally { AppDomain.CurrentDomain.AssemblyResolve -= Resolve; }
    }

    // Keep all transport types behind the resolver boundary, including the callback closures.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[] Download(IPEndPoint endpoint, byte[] expected)
    {
        if (typeof(NetManager).Assembly != library)
            throw new InvalidOperationException("Couldn't load the verified BZ MP network library.");
        var key = new byte[22];
        new byte[] { 0xc1, 0x42, 0x5a, 0x43, 0x4d, 0xd1 }.CopyTo(key, 0);
        Guid.NewGuid().ToByteArray().CopyTo(key, 6);
        var hello = new NetDataWriter();
        hello.Put("3.0.5");
        hello.Put(key);
        hello.Put(expected);
        byte[] result = null;
        int received = 0, requested = 0;
        var clock = Stopwatch.StartNew();
        long deadline = 20000, report = 2000;
        var listener = new EventBasedNetListener();
        var manager = new NetManager(listener) { IPv6Enabled = false, AutoRecycle = true };
        NetPeer host = null;
        listener.PeerDisconnectedEvent += (peer, info) =>
        {
            if (peer == host && (result == null || received < result.Length))
                throw new IOException("The host disconnected. Check the address and sharing settings. " + info.Reason);
        };
        listener.NetworkReceiveEvent += (peer, reader, channel, method) =>
        {
            var data = reader.RawData;
            int start = reader.Position;
            int length = reader.AvailableBytes;
            if (peer != host || channel != 0 || method != DeliveryMethod.ReliableOrdered ||
                length < Header || data[start + 5] != (result == null ? 0xd2 : 0xd4))
                throw new InvalidDataException("Unexpected response from the host.");
            for (int i = 0; i < key.Length; i++)
                if (i != 5 && data[start + i] != key[i])
                    throw new InvalidDataException("The response belongs to a different transfer.");
            int value = BitConverter.ToInt32(data, start + 22);
            if (result == null)
            {
                if (length != Header + 32 || value <= 0 || value > Limit ||
                    !data.Skip(start + Header).Take(32).SequenceEqual(expected))
                    throw new InvalidDataException("The host offered a different download or an invalid size.");
                result = new byte[value];
            }
            else
            {
                int count = Math.Min(Chunk, result.Length - received);
                if (value != received || received >= requested || length != Header + count)
                    throw new InvalidDataException("The host sent an invalid download block.");
                Buffer.BlockCopy(data, start + Header, result, received, count);
                received += count;
            }
            deadline = clock.ElapsedMilliseconds + 20000;
            while (requested < result.Length && requested - received < 4 * Chunk)
            {
                var request = new byte[Header];
                key.CopyTo(request, 0);
                request[5] = 0xd3;
                BitConverter.GetBytes(requested).CopyTo(request, 22);
                peer.Send(request, 0, DeliveryMethod.ReliableOrdered);
                requested += Chunk;
            }
        };
        try
        {
            if (!manager.Start(IPAddress.Any, IPAddress.IPv6Any, 0))
                throw new IOException("Couldn't open a local UDP port.");
            host = manager.Connect(endpoint, hello) ?? throw new IOException("Couldn't connect to the host.");
            while (result == null || received < result.Length)
            {
                manager.PollEvents(32);
                long now = clock.ElapsedMilliseconds;
                if (now > deadline || now > 600000) throw new TimeoutException("The download timed out.");
                if (now >= report && result != null)
                {
                    Console.WriteLine("Downloaded {0:N0} of {1:N0} KiB", received / 1024, (result.Length + 1023) / 1024);
                    report = now + 2000;
                }
                Thread.Sleep(2);
            }
        }
        finally { manager.Stop(); }
        if (!ModSet.Hash(result).SequenceEqual(expected))
            throw new InvalidDataException("The download doesn't match the host's SHA-256.");
        return result;
    }
}
