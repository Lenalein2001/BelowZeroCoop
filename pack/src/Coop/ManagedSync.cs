using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Diagnostics;
using UnityEngine;

namespace BelowZeroMods;

internal static class ManagedSync
{
    internal static byte[] Fingerprint { get; private set; } = new byte[32];
    internal static int Size { get; private set; }
    internal static volatile bool Failed;
    private static Func<byte[]> read;
    internal static Func<byte[],bool> ValidFrame { get; private set; } = data => data.Length == 0;
    private static Action<byte[]> apply;
    private static Action poll;
    private static Action<string> write;
    private static byte[] lastHost, lastRemote;
    private static long nextCheck, nextPoll;
    private static bool badValue;

    private static Assembly Translate(byte[] bytes,string path) => NautilusAdapter.LoadImage(bytes,path);

    internal static Type Library()
    {
        using var buffer = new MemoryStream();
        using var stream = typeof(ManagedSync).Assembly.GetManifestResourceStream("BelowZeroManaged.dll");
        stream.CopyTo(buffer);
        return Assembly.Load(buffer.ToArray()).GetType("BelowZeroManaged.PluginHost",true);
    }

    internal static void Start(string storage, string soloPlugins, GameObject manager, Func<Type,object> factory = null, string game = null)
    {
        Directory.CreateDirectory(storage);
        string log = Path.Combine(storage,"Bridge.log");
        File.WriteAllText(log,"Below Zero co-op mods 0.14.0" + Environment.NewLine);
        write = message => {
            try { File.AppendAllText(log,message + Environment.NewLine); }
            catch (IOException) { }
        };
        Type host = Library();
        var directory = ModShare.Prepare(storage, game);
        if (ModShare.Pistol!=null) write("Verified Tech Pistol model and icon for the active profile.");
        var nautilus = Path.Combine(soloPlugins,"Nautilus","Nautilus.dll");
        var id = (byte[])host.GetMethod("Start").Invoke(null, new object[] {
            directory, nautilus, manager, (Func<string,Assembly>)NautilusAdapter.Load,
            (Func<byte[],string,Assembly>)Translate, write, factory, (Action<string>)NautilusAdapter.AddSearchDirectory });
        read = (Func<byte[]>)host.GetMethod("ReadValues").CreateDelegate(typeof(Func<byte[]>));
        ValidFrame = (Func<byte[],bool>)host.GetMethod("ValidFrame").CreateDelegate(typeof(Func<byte[],bool>));
        apply = (Action<byte[]>)host.GetMethod("ApplyValues").CreateDelegate(typeof(Action<byte[]>));
        poll = (Action)host.GetMethod("PollFiles").CreateDelegate(typeof(Action));
        lastHost = read();
        if (id.Length != 32 || lastHost.Length > 4096) throw new InvalidDataException("Invalid managed plugin profile.");
        Size = lastHost.Length;
        Fingerprint = id;
        Transport.PublishPlugins(lastHost);
        write("Profile " + BitConverter.ToString(id).Replace("-",""));
    }

    internal static void Fail(string message)
    {
        Failed = true;
        write?.Invoke("Could not start co-op plugins. " + message);
        Notices.Enqueue("A co-op plugin failed. Check Bridge.log before joining.");
        UnityEngine.Debug.LogWarning("[BZ Mods] Could not start co-op plugins. " + message);
    }

    internal static void Tick(byte[] remote)
    {
        if (Failed || Size == 0) return;
        long now = Stopwatch.GetTimestamp();
        bool changed = !ReferenceEquals(remote,lastRemote);
        if (!changed && now < nextCheck) return;
        nextCheck = now + Stopwatch.Frequency / 8;
        try
        {
            if (remote != null)
            {
                // A fresh revision is applied immediately. Re-check public fields
                // periodically because a plugin can change them outside its menu.
                apply(remote);
                lastRemote = remote;
            }
            else
            {
                if (lastRemote != null)
                {
                    apply(null);
                    lastRemote = null;
                }
                if (now >= nextPoll)
                {
                    nextPoll = now + Stopwatch.Frequency;
                    poll();
                }
                var current = read();
                if (!current.SequenceEqual(lastHost))
                {
                    lastHost = current;
                    Transport.PublishPlugins(current);
                }
            }
            badValue = false;
        }
        catch (Exception e)
        {
            if (badValue) return;
            badValue = true;
            write?.Invoke("Plugin settings error. " + e.GetBaseException().Message);
            Notices.Enqueue("Couldn't apply a plugin setting. Check Bridge.log.");
        }
    }
}
