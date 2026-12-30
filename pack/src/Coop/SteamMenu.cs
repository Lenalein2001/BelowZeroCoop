using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Subnautica.Client.Modules;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BelowZeroMods;

// Keep BZ MP's group, save picker, invitation form and Steam negotiation.
// Only replace the contents of MultiplayerBase. A menu choice never selects
// a save, accepts a download, or changes the active pack.
internal static class SteamMenu
{
    private const int PageSize = 3;
    private static MainMenuRightSide owner;
    private static GameObject panel;
    private static RectTransform body;
    private static Button template, host, code, refresh, earlier, later, cancel;
    private static TextMeshProUGUI caption, heading, detail;
    private static readonly List<Button> rows = new();
    private static string requested, previous;
    private static int page;
    private static double checkAt, refreshAt, openAt;
    private static bool read, attached, visible;

    internal static string FriendName(string value)
    {
        if (string.IsNullOrEmpty(value)) return "Steam friend";
        var text = new StringBuilder();
        var elements = StringInfo.GetTextElementEnumerator(value);
        int count = 0;
        while (elements.MoveNext())
        {
            string part = elements.GetTextElement();
            if (part == "<" || part == ">" || char.IsControl(part, 0) || char.IsWhiteSpace(part, 0))
            {
                if (text.Length != 0 && text[text.Length - 1] != ' ') text.Append(' ');
                continue;
            }
            if (CharUnicodeInfo.GetUnicodeCategory(part,0) == UnicodeCategory.Format ||
                CharUnicodeInfo.GetUnicodeCategory(part,0) == UnicodeCategory.Surrogate) continue;
            if (++count > 24 || text.Length + part.Length > 56) { text.Append('…'); break; }
            text.Append(part);
        }
        var result = text.ToString().Trim();
        return result.Length == 0 ? "Steam friend" : result;
    }

    internal static int Pages(int count) => Math.Max(1, (count + PageSize - 1) / PageSize);
    internal static int ValidPage(int index, int count) => index >= 0 && index < Pages(count) ? index : 0;

    // Measurements are in the original save panel's 400 x 376 canvas units.
    // Use anchors so the game still applies its own scale and aspect ratio.
    internal static Rect FriendSlot(int index) => new(18, 147 + index * 52, 364, 47);

    private static void Place(RectTransform rect, Rect slot)
    {
        rect.pivot = new Vector2(.5f, .5f);
        rect.anchorMin = new Vector2(slot.xMin / 400, 1 - slot.yMax / 376);
        rect.anchorMax = new Vector2(slot.xMax / 400, 1 - slot.yMin / 376);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        rect.localScale = Vector3.one;
    }

    private static void Label(TextMeshProUGUI label, string text, float size)
    {
        var translation = label.GetComponent<TranslationLiveUpdate>();
        if (translation) translation.enabled = false;
        label.richText = false;
        label.fontSizeMax = size;
        label.fontSizeMin = Mathf.Min(size, 13f);
        label.fontSize = size;
        label.enableAutoSizing = true;
        label.enableWordWrapping = false;
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.raycastTarget = false;
        label.text = text;
    }

    private static TextMeshProUGUI Text(string name, string text, Rect slot, float size,
        TextAlignmentOptions alignment = TextAlignmentOptions.Center, bool muted = false)
    {
        var label = Object.Instantiate(template.transform.Find("Text").GetComponent<TextMeshProUGUI>(), body);
        label.name = name;
        Place(label.rectTransform, slot);
        Label(label, text, size);
        label.margin = Vector4.zero;
        label.alignment = alignment;
        label.color = muted ? new Color(.78f, .93f, 1f) : Color.white;
        label.gameObject.SetActive(true);
        return label;
    }

    private static Button ActionButton(Transform parent, string name, string title, Rect slot, Action action, float size = 17)
    {
        var button = Object.Instantiate(template, parent);
        button.name = name;
        Place((RectTransform)button.transform, slot);
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener(() => action());
        var label = button.transform.Find("Text").GetComponent<TextMeshProUGUI>();
        Label(label, title, size);
        var rect = label.rectTransform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(6, 0);
        rect.offsetMax = new Vector2(-6, 0);
        label.alignment = TextAlignmentOptions.Center;
        button.gameObject.SetActive(true);
        return button;
    }

    private static bool Idle => !SteamJoin.Busy && !SteamJoin.Joining &&
        (!uGUI.main.confirmation || !uGUI.main.confirmation.gameObject.activeSelf);

    private static void OpenHost()
    {
        if (Idle && SaveLoadManager.main != null && !SaveLoadManager.main.isLoading)
            MultiplayerMainMenu.OnHostGameButtonClick();
    }

    private static void OpenCode()
    {
        if (Idle) MultiplayerMainMenu.OnJoinGameButtonClick();
    }

    private static void Back()
    {
        if (Idle) MultiplayerMainMenu.OnSidebarMultiplayerButtonClick();
    }

    private static void Attach(MainMenuRightSide menu)
    {
        var group = menu.groups.First(g => g && g.name == MultiplayerMainMenu.MULTIPLAYER_BASE_GROUP_NAME);
        var originals = group.GetComponentsInChildren<Button>(true)
            .Where(b => b.transform.parent == group.transform && b.transform.Find("Text")).ToArray();
        if (originals.Length < 2) throw new InvalidOperationException("Missing BZ MP menu buttons.");
        template = originals[0];
        panel = group.gameObject;
        var root = new GameObject("CoopMultiplayer", typeof(RectTransform));
        var backButtons = new List<Button>();
        try
        {
            root.SetActive(false);
            body = (RectTransform)root.transform;
            body.SetParent(group.transform, false);
            Place(body, new Rect(0, 0, 400, 376));

            host = ActionButton(body, "CoopHost", "Host a world", new Rect(15, 49, 370, 54), OpenHost, 20);
            var inset = new GameObject("FriendList", typeof(RectTransform), typeof(Image));
            inset.transform.SetParent(body, false);
            Place((RectTransform)inset.transform, new Rect(13, 111, 374, 197));
            var image = inset.GetComponent<Image>();
            image.raycastTarget = false;
            image.color = new Color(.015f, .105f, .25f, .39f);
            Text("Title", "Steam friends", new Rect(24, 114, 191, 30), 18, TextAlignmentOptions.Left);
            caption = Text("Count", "", new Rect(218, 114, 158, 30), 15, TextAlignmentOptions.Right, true);
            heading = Text("Message", "", new Rect(21, 182, 358, 34), 20);
            detail = Text("Hint", "", new Rect(21, 216, 358, 29), 16, TextAlignmentOptions.Center, true);

            code = ActionButton(body, "CoopCode", "Join by code", new Rect(207, 316, 178, 45), OpenCode);
            refresh = ActionButton(body, "CoopRefresh", "Refresh list", new Rect(15, 316, 183, 45),
                () => { if (Idle) Refresh(); });
            earlier = ActionButton(body, "CoopPrevious", "Previous", new Rect(15, 316, 94, 45),
                () => { if (Idle && page > 0) { page--; Refresh(); } }, 15);
            later = ActionButton(body, "CoopNext", "Next", new Rect(114, 316, 84, 45),
                () => { if (Idle) { page++; Refresh(); } }, 15);
            cancel = ActionButton(body, "CoopCancel", "Cancel", new Rect(15, 316, 370, 45),
                () => { SteamJoin.CancelSearch(); refreshAt = 0; });

            earlier.gameObject.SetActive(false);
            later.gameObject.SetActive(false);
            cancel.gameObject.SetActive(false);

            // Preserve the actual BZ MP forms and their save, delete and connect handlers.
            foreach (var target in menu.groups.Where(g => g && (g.name == MultiplayerMainMenu.MULTIPLAYER_HOST_GROUP_NAME ||
                g.name == MultiplayerMainMenu.MULTIPLAYER_JOIN_GROUP_NAME)))
                backButtons.Add(ActionButton(target.transform, "CoopBack", "Back", new Rect(292, 10, 92, 32), Back, 15));

            foreach (var original in originals.Take(2)) original.gameObject.SetActive(false);
            previous = null;
            page = 0;
            attached = true;
            root.SetActive(true);
        }
        catch
        {
            foreach (var b in backButtons) if (b) Object.Destroy(b.gameObject);
            Object.Destroy(root);
            throw;
        }
    }

    private static void Refresh()
    {
        bool waiting = SteamJoin.Joining || SteamJoin.Busy;
        refreshAt = SteamJoin.Now + (waiting ? .5 : 4);
        var list = new List<(SteamTarget target,string label,Action join)>();
        if (!waiting) SteamJoin.ListFriends((id, label, join) => list.Add((id,label,join)));
        list.Sort((a,b) => a.target.Account.CompareTo(b.target.Account));
        page = ValidPage(page, list.Count);
        bool online = SteamJoin.Available;
        bool multiple = Pages(list.Count) > 1;
        string key = waiting ? "waiting" + SteamJoin.CanCancel + SteamJoin.WaitingForNetwork :
            online + "/" + page + "/" + list.Count + "/" + string.Join("|", list.Skip(page * PageSize).Take(PageSize)
                .Select(x => x.target.Argument + ":" + x.label.Length + ":" + x.label));
        if (previous == key) return;

        // A refresh must never redirect an in-progress click to a different person.
        foreach (var b in rows)
            if (b) { b.gameObject.SetActive(false); Object.Destroy(b.gameObject); }
        rows.Clear();
        host.interactable = !waiting;
        code.gameObject.SetActive(!waiting);
        cancel.gameObject.SetActive(waiting && SteamJoin.CanCancel);
        refresh.gameObject.SetActive(!waiting && !multiple);
        earlier.gameObject.SetActive(!waiting && multiple);
        earlier.interactable = page > 0;
        later.gameObject.SetActive(!waiting && multiple);
        later.interactable = page + 1 < Pages(list.Count);
        caption.text = waiting ? "" : multiple ? $"Page {page + 1} of {Pages(list.Count)}" :
            list.Count > 0 ? list.Count + " hosting" : online ? "Online" : "Offline";
        heading.gameObject.SetActive(list.Count == 0);
        detail.gameObject.SetActive(list.Count == 0);
        if (waiting)
        {
            heading.text = SteamJoin.WaitingForNetwork ? "Waiting for NetBird…" : "Connecting to your friend…";
            detail.text = SteamJoin.WaitingForNetwork ? "We'll join when the network is ready." : "";
        }
        else if (list.Count == 0)
        {
            heading.text = online ? "No friends hosting yet" : "Sign in to Steam to see friends";
            detail.text = online ? "This list refreshes automatically." : "You can still join with a code.";
        }
        foreach (var choice in list.Skip(page * PageSize).Take(PageSize))
        {
            rows.Add(ActionButton(body, "CoopFriend" + rows.Count, choice.label, FriendSlot(rows.Count), () =>
            {
                if (!Idle) return;
                choice.join();
                refreshAt = 0;
            }));
        }
        previous = key;
    }

    internal static void Tick()
    {
        double now = SteamJoin.Now;
        if (now < checkAt) return;
        checkAt = now + .25;
        try
        {
            if (!read && ModShare.Storage != null)
            {
                read = true;
                requested = LaunchMenu.Take(ModShare.Storage);
            }
            if (SteamJoin.Joining || SteamJoin.Busy) requested = null;
            var menu = MainMenuRightSide.main;
            if (!menu || !SteamJoin.Ready())
            {
                if (!menu && attached)
                {
                    attached = visible = false;
                    owner = null;
                    panel = null;
                    template = null;
                    rows.Clear();
                }
                return;
            }
            if (owner != menu)
            {
                owner = menu;
                attached = visible = false;
                rows.Clear();
                openAt = now + .75;
                return;
            }
            if (now < openAt) return;
            if (!attached) Attach(menu);
            if (requested != null && SaveLoadManager.main != null && !SaveLoadManager.main.isLoading)
            {
                var target = requested;
                requested = null;
                if ((!uGUI.main.confirmation || !uGUI.main.confirmation.gameObject.activeSelf) &&
                    !menu.groups.Any(g => g && g != menu.homeGroup && g.gameObject.activeInHierarchy))
                {
                    if (target == LaunchMenu.Host) OpenHost();
                    else Back();
                }
            }
            if (!panel || !panel.activeInHierarchy) { visible = false; return; }
            if (!visible) { page = 0; previous = null; }
            if (!visible || now >= refreshAt || SteamJoin.Joining && previous?.StartsWith("waiting") != true) Refresh();
            visible = true;
        }
        catch (Exception ex)
        {
            requested = null;
            checkAt = now + 15;
            Debug.LogWarning("[BZ Mods] Could not open the co-op menu. " + ex.GetType().Name);
        }
    }
}
