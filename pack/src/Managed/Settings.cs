using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using BepInEx.Configuration;
using HarmonyLib;

namespace BelowZeroManaged;

// Only fixed-width values cross the wire. Types, ranges, keys and callbacks
// come from the locally installed plugin. No remote names, paths, or JSON.
internal static class Settings
{
    private sealed class Slot
    {
        internal string Name;
        internal Type Kind;
        internal Func<object> Get;
        internal Action<object> Set;
        internal Func<object,bool> Valid;
        internal Action Notify;
        internal ConfigEntryBase Entry;
        internal HashSet<long> EnumValues;
        internal bool CustomConstraint;
        internal int Index;
        internal long Pack(object value)
        {
            if (Kind == typeof(float)) return BitConverter.ToInt32(BitConverter.GetBytes((float)value),0);
            if (Kind == typeof(double)) return BitConverter.DoubleToInt64Bits((double)value);
            return Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }
        internal object Unpack(long raw,bool onSocket = false)
        {
            object value;
            if (Kind == typeof(float)) value = BitConverter.ToSingle(BitConverter.GetBytes(checked((int)raw)),0);
            else if (Kind == typeof(double)) value = BitConverter.Int64BitsToDouble(raw);
            else if (Kind.IsEnum) value = Enum.ToObject(Kind,raw);
            else value = Convert.ChangeType(raw,Kind,CultureInfo.InvariantCulture);
            if (Pack(value) != raw || value is float f && (float.IsNaN(f) || float.IsInfinity(f)) ||
                value is double d && (double.IsNaN(d) || double.IsInfinity(d)) ||
                Kind.IsEnum && !EnumValues.Contains(raw) || Valid != null && (!onSocket || !CustomConstraint) && !Valid(value))
                throw new InvalidDataException("Invalid plugin setting " + Name);
            return value;
        }
    }

    private static readonly SortedDictionary<string,Slot> pending = new(StringComparer.Ordinal);
    private static readonly Dictionary<ConfigEntryBase,Slot> guarded = new();
    private static readonly HashSet<object> owners = new();
    private static readonly HashSet<object> menus = new();
    private static readonly List<Action> polls = new();
    private static Slot[] slots;
    private static object[] local;
    private static volatile object[] authority;
    [ThreadStatic] private static bool applying;
    private static Action<string> warn;
    private static readonly string[] Private = { "password","passphrase","token","secret","apikey","privatekey","authkey",
        "account","steamid","identifier","credential","keybind","hotkey","shortcut","address","connection","serverip",
        "userid","pincode","accesscode","securitycode","passcode","invitecode","authorization","authentication","joinkey" };

    private static bool Shared(Type kind,string name)
    {
        string normalized = new string(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        if (Private.Any(normalized.Contains) || normalized.EndsWith("pin",StringComparison.Ordinal) ||
            kind == typeof(UnityEngine.KeyCode)) return false;
        return kind == typeof(bool) || kind == typeof(int) || kind == typeof(byte) || kind == typeof(short) ||
            kind == typeof(float) || kind == typeof(double) || kind == typeof(uint) || kind == typeof(ushort) ||
            kind == typeof(sbyte) || kind == typeof(long) ||
            kind.IsEnum && Enum.GetUnderlyingType(kind) != typeof(ulong) && !kind.IsDefined(typeof(FlagsAttribute),false);
    }

    internal static void AddBep(string id,ConfigFile file)
    {
        int count = pending.Count;
        foreach (var pair in file)
        {
            var entry = pair.Value;
            if (!Shared(entry.SettingType,pair.Key.Section + "/" + pair.Key.Key)) continue;
            var acceptable = entry.Description.AcceptableValues;
            var slot = new Slot {
                Name = "bep/" + id + "/" + pair.Key.Section + "/" + pair.Key.Key,
                Kind = entry.SettingType, Entry = entry, Get = () => entry.BoxedValue, Set = v => entry.BoxedValue = v,
                CustomConstraint = acceptable != null && acceptable.GetType().Assembly != typeof(ConfigFile).Assembly,
                Valid = v => acceptable?.IsValid(v) ?? true };
            pending.Add(slot.Name,slot);
        }
        if (pending.Count == count) return;
        owners.Add(file);
        Watch(file.ConfigFilePath, () => {
            bool save = file.SaveOnConfigSet;
            try { file.SaveOnConfigSet = false; file.Reload(); }
            finally { file.SaveOnConfigSet = save; }
        });
    }

    private static void Watch(string path,Action reload)
    {
        DateTime last = File.GetLastWriteTimeUtc(path);
        polls.Add(() => {
            var file = new FileInfo(path);
            if (!file.Exists || last == file.LastWriteTimeUtc || file.Length == 0 || file.Length > 1024*1024) return;
            last = file.LastWriteTimeUtc;
            reload();
        });
    }

    public static void PollFiles()
    {
        if (authority != null) return;
        foreach (var poll in polls)
            try { poll(); }
            catch (Exception e) { warn("Couldn't reload a plugin file. " + e.GetBaseException().GetType().Name); }
    }

    private static object Member(object target,string key) =>
        AccessTools.Field(target.GetType(),key)?.GetValue(target) ?? AccessTools.Property(target.GetType(),key)?.GetValue(target);

    internal static void AddNautilus(Assembly library)
    {
        var panel = library.GetType("Nautilus.Patchers.OptionsPanelPatcher",true);
        var registry = (IDictionary)AccessTools.Field(panel,"modOptions").GetValue(null);
        foreach (var menu in registry.Values)
        {
            var metadata = Member(menu,"ConfigFileMetadata");
            if (metadata == null) continue;
            var config = Member(metadata,"Config");
            var type = config.GetType();
            if (type.Assembly == library) continue; // framework preferences are local
            var notify = metadata.GetType().GetMethods(BindingFlags.Instance|BindingFlags.NonPublic)
                .Single(m => m.Name == "InvokeOnChangeEvents" && !m.IsGenericMethod && m.GetParameters().Length == 2);
            int count = pending.Count;
            foreach (var item in ((IDictionary)Member(metadata,"ModOptionAttributesMetadata")).Values)
            {
                var attr = Member(item,"ModOptionAttribute");
                var member = Member(item,"MemberInfoMetadata");
                string name = (string)Member(member,"Name");
                Type kind = (Type)Member(member,"ValueType");
                if (!Shared(kind,name)) continue;
                var field = AccessTools.Field(type,name);
                var prop = AccessTools.Property(type,name);
                if (field == null && (prop == null || !prop.CanWrite || !prop.CanRead)) continue;
                var slot = new Slot {
                    Name = "naut/" + type.Assembly.GetName().Name + "/" + type.FullName + "/" + name,
                    Kind = kind, Get = () => field != null ? field.GetValue(config) : prop.GetValue(config),
                    Set = v => { if (field != null) field.SetValue(config,v); else prop.SetValue(config,v); },
                    Notify = () => notify.Invoke(metadata,new[]{item,menu}) };
                switch (attr.GetType().Name)
                {
                    case "ToggleAttribute" when kind == typeof(bool): break;
                    case "SliderAttribute":
                        double min = Convert.ToDouble(Member(attr,"Min")), max = Convert.ToDouble(Member(attr,"Max"));
                        slot.Valid = v => Convert.ToDouble(v) >= min && Convert.ToDouble(v) <= max;
                        break;
                    case "ChoiceAttribute" when kind == typeof(int):
                        int choices = ((string[])Member(attr,"Options"))?.Length ?? 0;
                        if (choices < 1) continue;
                        slot.Valid = v => (int)v >= 0 && (int)v < choices;
                        break;
                    case "ChoiceAttribute" when kind.IsEnum: break;
                    default: continue;
                }
                pending.Add(slot.Name,slot);
            }
            if (pending.Count == count) continue;
            menus.Add(menu);
            owners.Add(config);
            Watch((string)Member(config,"JsonFilePath"),() => type.GetMethod("Load",new[]{typeof(bool)}).Invoke(config,new object[]{false}));
        }
        if (menus.Count == 0) return;
        var patch = new Harmony("lena.bz.nautilus.settings");
        foreach (var method in library.GetType("Nautilus.Json.ConfigFile",true).GetMethods()
            .Where(m => m.Name == "Save" || m.Name == "SaveWithConverters" || m.Name == "Load" || m.Name == "LoadWithConverters"))
            patch.Patch(method,prefix:new HarmonyMethod(typeof(Settings),nameof(AllowFile)));
        patch.Patch(AccessTools.Method(library.GetType("Nautilus.Options.ModOptions",true),"AddOptionsToPanel"),
            prefix:new HarmonyMethod(typeof(Settings),nameof(AllowMenu)));
    }

    private static bool AllowFile(object __instance) => authority == null || !owners.Contains(__instance);
    private static bool AllowMenu(object __instance) => authority == null || !menus.Contains(__instance);

    // Revert guest writes before BepInEx can save them or notify subscribers.
    private static bool AllowChange(ConfigEntryBase __1)
    {
        var expected = authority;
        if (expected == null || applying || !guarded.TryGetValue(__1,out var slot)) return true;
        var value = expected[slot.Index];
        if (!Equals(value,slot.Get())) slot.Set(value);
        return false;
    }

    internal static void Freeze(StringBuilder schema, Action<string> log)
    {
        warn = log;
        if (pending.Count > 512) throw new InvalidDataException("The co-op plugins have more than 512 shared settings.");
        slots = pending.Values.ToArray();
        for (int i = 0; i < slots.Length; ++i)
        {
            var slot = slots[i];
            slot.Index = i;
            if (slot.Kind.IsEnum) slot.EnumValues = new HashSet<long>(Enum.GetValues(slot.Kind).Cast<object>().Select(slot.Pack));
            if (slot.Entry != null) guarded.Add(slot.Entry,slot);
            schema.Append(slot.Name).Append(':').AppendLine(slot.Kind.FullName);
        }
        if (guarded.Count != 0)
        {
            var patch = new Harmony("lena.bz.bep.settings");
            foreach (string method in new[]{"Save","Reload"})
                patch.Patch(AccessTools.Method(typeof(ConfigFile),method),prefix:new HarmonyMethod(typeof(Settings),nameof(AllowFile)));
            patch.Patch(AccessTools.Method(typeof(ConfigFile),"OnSettingChanged"),
                prefix:new HarmonyMethod(typeof(Settings),nameof(AllowChange)));
        }
        log("Sharing " + slots.Length + " managed plugin settings.");
    }

    public static byte[] ReadValues()
    {
        using var buffer = new MemoryStream(slots.Length * 8);
        using var writer = new BinaryWriter(buffer);
        foreach (var slot in slots)
        {
            long raw = slot.Pack(slot.Get());
            slot.Unpack(raw);
            writer.Write(raw);
        }
        return buffer.ToArray();
    }

    // Socket-side checks never invoke a plugin's user-defined validator or setter.
    public static bool ValidFrame(byte[] bytes)
    {
        if (bytes == null || bytes.Length != slots.Length * 8) return false;
        try
        {
            for (int i = 0; i < slots.Length; ++i) slots[i].Unpack(BitConverter.ToInt64(bytes,i*8),true);
            return true;
        }
        catch (Exception) { return false; }
    }

    public static void ApplyValues(byte[] bytes)
    {
        if (bytes == null && authority == null) return;
        if (bytes != null && bytes.Length != slots.Length * 8) throw new InvalidDataException("Invalid plugin snapshot length.");
        object[] target = local;
        if (bytes != null)
        {
            target = new object[slots.Length];
            for (int i = 0; i < slots.Length; ++i) target[i] = slots[i].Unpack(BitConverter.ToInt64(bytes,i*8));
            local ??= slots.Select(s => s.Get()).ToArray();
        }
        authority = target; // Keep saving disabled during restoration as well.
        applying = true;
        try
        {
            foreach (var slot in slots)
            {
                object next = target[slot.Index];
                if (Equals(slot.Get(),next)) continue;
                slot.Set(next);
                try { slot.Notify?.Invoke(); }
                catch (Exception) { warn("A plugin couldn't refresh " + slot.Name + "."); }
            }
        }
        finally
        {
            applying = false;
            if (bytes == null) { authority = null; local = null; }
        }
    }
}
