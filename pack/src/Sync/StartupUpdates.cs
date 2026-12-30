using System;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Threading;
using System.Threading.Tasks;

namespace BelowZeroMods;

// Anonymous, read-only transport. Neither a host nor a downloaded file can
// choose the update server, executable path or key.
internal static class ReleaseChannel
{
    internal const string Releases="https://github.com/Lenalein2001/BelowZeroCoop/releases/";
    // Keep the tiny signed receipt on the raw CDN. An ordinary launch needs
    // neither the releases API nor a redirect to a temporary asset URL.
    internal const string Latest="https://raw.githubusercontent.com/Lenalein2001/BelowZeroCoop/main/BelowZeroCoop.receipt";
    internal static string Asset(int version)
    {
        string v=LauncherRelease.Name(version);
        return Releases+"download/v"+v+"/BelowZeroCoop-"+v+".exe";
    }

    internal static bool Allowed(Uri uri)
    {
        if(uri==null || !uri.IsAbsoluteUri || uri.Scheme!=Uri.UriSchemeHttps || !uri.IsDefaultPort ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment))return false;
        return uri.AbsoluteUri==Latest || uri.IdnHost=="release-assets.githubusercontent.com" || uri.IdnHost=="objects.githubusercontent.com" ||
            (uri.IdnHost=="github.com" && uri.AbsoluteUri.StartsWith(Releases,StringComparison.Ordinal));
    }

    internal static byte[] ReadExact(Stream stream,int size)
    {
        if(size<1 || size>LauncherRelease.Limit)throw new InvalidDataException();
        var result=new byte[size];
        int offset=0;
        while(offset<size)
        {
            int read=stream.Read(result,offset,size-offset);
            if(read<=0)throw new EndOfStreamException();
            offset+=read;
        }
        if(stream.ReadByte()!=-1)throw new InvalidDataException();
        return result;
    }

    private static byte[] Fetch(Uri url,int size,int timeout,CancellationToken cancel)
    {
        for(int hops=0;hops<=4;hops++)
        {
            cancel.ThrowIfCancellationRequested();
            if(!Allowed(url))throw new InvalidDataException();
            var request=WebRequest.CreateHttp(url);
            request.UserAgent="BelowZeroCoop/"+LauncherRelease.Name(LauncherRelease.Current);
            request.AllowAutoRedirect=false;
            request.CachePolicy=new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            request.AutomaticDecompression=DecompressionMethods.None;
            request.Timeout=Math.Min(40000,timeout);
            request.ReadWriteTimeout=Math.Min(20000,timeout);
            using var registration=cancel.Register(request.Abort);
            using var response=(HttpWebResponse)request.GetResponse();
            int status=(int)response.StatusCode;
            if(status==301 || status==302 || status==303 || status==307 || status==308)
            {
                if(!Uri.TryCreate(url,response.Headers[HttpResponseHeader.Location],out var next))
                    throw new InvalidDataException();
                url=next;
                continue;
            }
            if(status!=200 || (response.ContentLength>=0 && response.ContentLength!=size) ||
                (!string.IsNullOrEmpty(response.ContentEncoding) && response.ContentEncoding!="identity"))throw new InvalidDataException();
            using var stream=response.GetResponseStream();
            return ReadExact(stream,size);
        }
        throw new InvalidDataException();
    }

    internal static bool Transient(WebException e)
    {
        using var response=e.Response as HttpWebResponse;
        if(response!=null)return (int)response.StatusCode>=500 || response.StatusCode==HttpStatusCode.RequestTimeout;
        return e.Status==WebExceptionStatus.Timeout || e.Status==WebExceptionStatus.ConnectFailure ||
            e.Status==WebExceptionStatus.ConnectionClosed || e.Status==WebExceptionStatus.ReceiveFailure ||
            e.Status==WebExceptionStatus.KeepAliveFailure;
    }

    private static byte[] ReadAsset(string address,int size,int timeout,CancellationToken cancel)
    {
        for(int attempt=0;;attempt++)
        {
            try {return Fetch(new Uri(address),size,timeout,cancel);}
            catch(WebException e)
            {
                if(!Transient(e) || attempt!=0 || size==LauncherRelease.ReceiptSize || cancel.IsCancellationRequested)throw;
                if(cancel.WaitHandle.WaitOne(750))throw;
            }
        }
    }

    // DNS and system proxy discovery can outlast HttpWebRequest.Timeout on
    // .NET Framework. Only the waiting caller may stage bytes, never this task.
    internal static byte[] Download(string address,int size,int timeout)
    {
        using var limit=new CancellationTokenSource();
        var cancel=limit.Token;
        var worker=Task.Run(()=>ReadAsset(address,size,timeout,cancel));
        var end=Task.Delay(timeout,cancel);
        if(Task.WhenAny(worker,end).GetAwaiter().GetResult()!=worker)
        {
            _=worker.ContinueWith(t=>{_ = t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
            limit.Cancel();
            throw new TimeoutException();
        }
        limit.Cancel();
        return worker.GetAwaiter().GetResult();
    }
}

internal static partial class GuestSetup
{
    public static string StartupUpdate(Version running,Action<string> progress,bool retry) =>
        CheckRelease(LauncherRelease.Number(running),progress,retry,ReleaseChannel.Download);

    internal static string CheckRelease(int current,Action<string> progress,bool retry,Func<string,int,int,byte[]> get)
    {
        Program.CheckClosed();
        try
        {
            var active=ActiveRelease();
            var pending=LauncherRelease.Pending(Storage,out _);
            // Complete the already selected transaction first. Never replace
            // an acknowledged Steam handoff or start a chain of installers.
            if(active?.Version>current || pending?.Version==current ||
                (pending?.Version>current && !Tried(pending)))return "local";
            progress("Checking for launcher updates…");
            var release=LauncherRelease.Verify(get(ReleaseChannel.Latest,LauncherRelease.ReceiptSize,6000));
            if(release==null)throw new InvalidDataException();
            if(release.Version<current)return "ahead";
            if(release.Version==current)
            {
                // First startup of the public EXE can still have a private
                // test receipt. Setup verifies the actual image before use.
                if(active?.Version==current && active.Digest!=release.Digest && !PreviousTest(active,release))
                    throw new InvalidDataException();
                return "current";
            }
            if(pending!=null && (pending.Version>release.Version ||
                (pending.Version==release.Version && pending.Digest!=release.Digest)))return "local";
            if(!retry && Tried(release))return "tried";

            progress("Downloading Below Zero Co-op "+LauncherRelease.Name(release.Version)+"…");
            var image=get(ReleaseChannel.Asset(release.Version),release.Size+LauncherRelease.ReceiptSize,90000);
            progress("Verifying the launcher update…");
            if(!release.Matches(image))throw new InvalidDataException();
            Program.CheckClosed();
            if(!LauncherRelease.Stage(Storage,image,current))throw new InvalidDataException();
            return "staged";
        }
        catch(InvalidDataException){return "invalid";}
        catch(EndOfStreamException){return "invalid";}
        catch(Exception e) when(e is IOException || e is WebException || e is UnauthorizedAccessException ||
            e is TimeoutException || e is OperationCanceledException || e is UriFormatException ||
            e is System.Security.SecurityException || e is System.Net.ProtocolViolationException)
        {
            return "unavailable";
        }
    }
}
