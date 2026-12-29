using System;
using System.Globalization;

namespace BelowZeroMods;

// Steam never supplies a network address, plugin, command, or launch path.
// The public argument only identifies a friend and a short-lived hosting session.
internal readonly struct SteamTarget
{
    internal const string Switch = "+bzfriend";
    internal readonly ulong Account;
    internal readonly Guid Session;
    internal SteamTarget(ulong account, Guid session) { Account=account; Session=session; }
    internal string Argument => Switch+" "+Account.ToString(CultureInfo.InvariantCulture)+"."+Session.ToString("N");

    internal static bool Parse(string[] args, out SteamTarget target)
    {
        target=default;
        if(args==null || args.Length>128) return false;
        int n=Array.IndexOf(args,Switch);
        if(n<0 || n+1>=args.Length || Array.LastIndexOf(args,Switch)!=n) return false;
        string s=args[n+1];
        if(s==null || s.Length!=50 || s[17]!='.' ||
            !ulong.TryParse(s.Substring(0,17),NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) ||
            id<=76561197960265728UL || id>76561197960265728UL+uint.MaxValue ||
            !Guid.TryParseExact(s.Substring(18),"N",out Guid session) || session==Guid.Empty) return false;
        target=new SteamTarget(id,session);
        return true;
    }

    internal static bool Parse(string text, out SteamTarget target)
    {
        target=default;
        return text!=null && text.Length<=1024 &&
            Parse(text.Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries),out target);
    }
}
