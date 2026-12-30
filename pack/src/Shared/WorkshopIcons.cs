using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace BelowZeroMods;

internal static class WorkshopIcons
{
    private static readonly Dictionary<string,Sprite> Cache=new(StringComparer.Ordinal);
    private static readonly HashSet<string> Failed=new(StringComparer.Ordinal);
    internal static int Revision { get; private set; }
#if COOP
    // Unity may request a thumbnail before its final block arrives. Retry that
    // lookup once, and retire only guest sprites when the connection changes.
    private static readonly HashSet<string> Session=new(StringComparer.Ordinal);
    private static IconStream.Receiver current;
    private static int ready;
    internal static void RefreshSession()
    {
        var next=Transport.IconSession;
        int mask=next?.Ready??0;
        bool changed=!ReferenceEquals(current,next);
        if(!changed && mask==ready)return;
        if(ready!=0 || mask!=0)Revision++;
        ready=mask;
        if(!changed)return;
        current=next;
        foreach(string name in Session)
        {
            Failed.Remove(name);
            if(Cache.TryGetValue(name,out var old))
            {
                Cache.Remove(name);
                if(old)
                {
                    if(old.texture)UnityEngine.Object.Destroy(old.texture);
                    UnityEngine.Object.Destroy(old);
                }
            }
        }
        Session.Clear();
    }
#endif

    internal static byte[] Read(string name)
    {
        using var stream=typeof(WorkshopIcons).Assembly.GetManifestResourceStream("BelowZeroMods."+name+".png");
        if(stream==null || stream.Length>65536) throw new InvalidDataException("Missing or invalid workshop icon.");
        using var reader=new BinaryReader(stream);
        return reader.ReadBytes((int)stream.Length);
    }

    internal static (string File,int Length,string Digest) Asset(string name) => WorkshopArt.Asset(name);
    internal static byte[] Supplied(string name,string game,string home)=>WorkshopArt.Supplied(name,game,home);

    internal static byte[] Resolve(string name,string game,string home)
    {
#if COOP
        var remote=Transport.Icon(name);
        if(remote!=null)return remote;
#endif
        return Supplied(name,game,home);
    }

    internal static Sprite Locker(TechType recipe)
    {
        var item=Workshop.Lookup(recipe);
        if(item==null)return null;
        return TryGet(item.Name,out var icon)?icon:SpriteManager.Get(item.Model);
    }

    // SpriteManager can run before the atlas is ready. This is called only
    // from the deferred UI hook, and falls back to the matching vanilla model.
    internal static bool TryGet(string name,out Sprite sprite)
    {
#if COOP
        if(WorkshopArt.Slot(name)>=0)RefreshSession();
#endif
        if(Cache.TryGetValue(name,out sprite) && sprite) return true;
#if COOP
        if(current!=null && current.Get(name)!=null && Session.Add(name))
        {
            Failed.Remove(name);
        }
#endif
        if(Failed.Contains(name)) return false;
        if(name==Workshop.Lookup(Workshop.Pistol).Name && PistolModel.TryIcon(out sprite))
        {
            Cache[name]=sprite;
            return true;
        }
        if(name=="BZTechPistol" || Asset(name).File!=null)
        {
            Texture2D texture=null;
            try
            {
                var png=name=="BZTechPistol"?Read(name):Resolve(name,
                    Path.GetFullPath(Path.Combine(Application.dataPath,"..")),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BelowZeroCoopMods"));
                if(png==null){Failed.Add(name);return false;}
                texture=new Texture2D(2,2,TextureFormat.RGBA32,false) {
                    name=name,hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear };
                if(!ImageConversion.LoadImage(texture,png,true)) throw new InvalidDataException("Unreadable icon.");
                sprite=Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),new Vector2(.5f,.5f),100,0,SpriteMeshType.FullRect);
                sprite.name=name;
                sprite.hideFlags=HideFlags.HideAndDontSave;
                Cache[name]=sprite;
                return true;
            }
            catch(Exception e)
            {
                if(texture) UnityEngine.Object.Destroy(texture);
                Failed.Add(name);
                Debug.LogWarning("[BZ Mods] Could not load "+name+" icon. "+e.Message);
                return false;
            }
        }
        return false;
    }
}
