using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace BelowZeroMods;

internal static class WorkshopIcons
{
    private static readonly Dictionary<string,Sprite> Cache=new(StringComparer.Ordinal);
    private static readonly HashSet<string> Failed=new(StringComparer.Ordinal);

    internal static byte[] Read(string name)
    {
        using var stream=typeof(WorkshopIcons).Assembly.GetManifestResourceStream("BelowZeroMods."+name+".png");
        if(stream==null || stream.Length>65536) throw new InvalidDataException("Missing or invalid workshop icon.");
        using var reader=new BinaryReader(stream);
        return reader.ReadBytes((int)stream.Length);
    }

    private static bool IsWorkshopIcon(string name) => Array.Exists(Workshop.Entries,item=>item.Name==name) ||
        Array.Exists(Modules.All,item=>item.Name==name);

    // SpriteManager can run before the atlas is ready. This is called only
    // from the deferred UI hook, and falls back to the matching vanilla model.
    internal static bool TryGet(string name,out Sprite sprite)
    {
        if(Cache.TryGetValue(name,out sprite) && sprite) return true;
        if(Failed.Contains(name)) return false;
        if(name==Workshop.Lookup(Workshop.Pistol).Name && PistolModel.TryIcon(out sprite))
        {
            Cache[name]=sprite;
            return true;
        }
        if(IsWorkshopIcon(name))
        {
            Texture2D texture=null;
            try
            {
                var png=Read(name);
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
