using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BelowZeroMods;

internal sealed partial class Runtime
{
    // Nautilus BZ looks for the literal "Mods" tab in its AddTabs postfix.
    // Put our rows first so another mod's final heading never owns them.
    // The same layout also works in solo without a Nautilus installation.
    [HarmonyPatch(typeof(uGUI_OptionsPanel), "AddTabs")]
    private static class Menu
    {
        private sealed class Section
        {
            internal int Index;
            internal Button Button;
            internal RectTransform Arrow;
            internal readonly List<GameObject> Rows = new();
            internal readonly List<Selectable> Inputs = new();

            internal void Show(bool open)
            {
                expanded[Index] = open;
                Arrow.localEulerAngles = new Vector3(0, 0, open ? -90 : 0);
                foreach (var row in Rows) if (row) row.SetActive(open);
            }
        }

        private static readonly bool[] expanded = new bool[Rules.Sections.Length];
        private static readonly List<Section> sections = new();
        private static readonly Selectable[] controls = new Selectable[Rules.Options.Length];
        private static readonly Color Gold = new(1f, .78f, .13f);
        private static readonly Color Hint = new(.78f, .92f, 1f);
        private static readonly Action<uGUI_TabbedControlsPanel,int,Selectable> First =
            AccessTools.MethodDelegate<Action<uGUI_TabbedControlsPanel,int,Selectable>>(
                AccessTools.Method(typeof(uGUI_TabbedControlsPanel), "SetFirstSelectable"));
        private static RectTransform content;
        private static TextMeshProUGUI status;
        private static Rules displayed;
        private static bool updating, wasEditor, visible;

        private static int ModsTab(uGUI_OptionsPanel panel)
        {
            for (int i = 0; i < panel.tabsContainer.childCount; i++)
            {
                var caption = panel.tabsContainer.GetChild(i).GetComponentInChildren<TextMeshProUGUI>(true);
                if (caption && caption.text == "Mods") return i;
            }
            return panel.AddTab("Mods");
        }

        private static GameObject Line(string name, float height)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(LayoutElement));
            var rect = (RectTransform)obj.transform;
            rect.SetParent(content, false);
            rect.anchorMin = new Vector2(0, 1);
            rect.anchorMax = Vector2.one;
            rect.sizeDelta = new Vector2(0, height);
            var layout = obj.GetComponent<LayoutElement>();
            layout.preferredHeight = layout.minHeight = height;
            return obj;
        }

        private static TextMeshProUGUI Caption(GameObject row, TextMeshProUGUI template, string value, bool heading)
        {
            var label = Instantiate(template, row.transform, false);
            var language = label.GetComponent<TranslationLiveUpdate>();
            if (language) language.enabled = false;
            var rect = label.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(heading ? 46 : 10, 0);
            rect.offsetMax = new Vector2(-14, 0);
            rect.localScale = Vector3.one;
            label.margin = Vector4.zero;
            label.raycastTarget = false;
            label.richText = false;
            label.enableWordWrapping = false;
            label.enableAutoSizing = true;
            label.fontSizeMin = heading ? 25 : 17;
            label.fontSizeMax = heading ? 29 : 21;
            label.fontSize = label.fontSizeMax;
            label.fontStyle = heading ? FontStyles.Bold : FontStyles.Normal;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.color = heading ? Gold : Hint;
            label.text = value;
            label.gameObject.SetActive(true);
            return label;
        }

        private static Section Heading(uGUI_OptionsPanel panel, TextMeshProUGUI template, int index)
        {
            var title = Rules.Sections[index].Title;
            var row = Line("BZSection " + title, 50);
            var background = row.AddComponent<Image>();
            var button = row.AddComponent<Button>();
            button.targetGraphic = background;
            var colors = button.colors;
            colors.normalColor = new Color(.2f, .7f, 1f, .04f);
            colors.highlightedColor = colors.selectedColor = new Color(.3f, .8f, 1f, .28f);
            colors.pressedColor = new Color(.3f, .8f, 1f, .45f);
            button.colors = colors;
            Caption(row, template, title, true);

            var icon = new GameObject("Chevron", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            var next = panel.choiceOptionPrefab.transform.Find("Choice/Background/NextButton");
            icon.sprite = next.GetComponentInChildren<Image>(true).sprite;
            icon.preserveAspect = true;
            icon.raycastTarget = false;
            var arrow = icon.rectTransform;
            arrow.SetParent(row.transform, false);
            arrow.anchorMin = arrow.anchorMax = new Vector2(0, .5f);
            arrow.anchoredPosition = new Vector2(23, 0);
            arrow.sizeDelta = new Vector2(35, 35);

            var group = new Section { Index = index, Button = button, Arrow = arrow };
            button.onClick.AddListener(() =>
            {
                group.Show(!expanded[index]);
                LinkVisible();
                LayoutRebuilder.MarkLayoutForRebuild(content);
            });
            return group;
        }

        // Skip collapsed rows and read-only guest controls on a keyboard or controller.
        // Leave the navigation within third-party sections to their owners.
        private static void LinkVisible()
        {
            Selectable previous = null;
            void Link(Selectable item)
            {
                if (!item || !item.interactable) return;
                var nav = item.navigation;
                nav.mode = Navigation.Mode.Explicit;
                nav.selectOnUp = previous;
                nav.selectOnDown = null;
                item.navigation = nav;
                if (previous)
                {
                    nav = previous.navigation;
                    nav.selectOnDown = item;
                    previous.navigation = nav;
                }
                previous = item;
            }
            foreach (var section in sections)
            {
                Link(section.Button);
                if (expanded[section.Index])
                    foreach (var input in section.Inputs) Link(input);
            }
            if (!previous || sections.Count == 0) return;
            var last = sections[sections.Count - 1].Rows.Last();
            for (int i = last.transform.GetSiblingIndex() + 1; i < content.childCount; i++)
            {
                var child = content.GetChild(i);
                if (!child.gameObject.activeSelf) continue;
                var next = child.GetComponentInChildren<Selectable>(true);
                if (!next || !next.interactable) continue;
                var nav = previous.navigation;
                nav.selectOnDown = next;
                previous.navigation = nav;
                nav = next.navigation;
                nav.selectOnUp = previous;
                next.navigation = nav;
                break;
            }
        }

        private static bool Available(Key key) =>
#if COOP
            key < Key.ScannerBoost || VortexPolicy.Available(key);
#else
            Rules.VisibleInSolo(key);
#endif

        private static void AddSetting(uGUI_OptionsPanel panel, int tab, Section group, Key key,
            Rules view, TextMeshProUGUI template)
        {
            var opt = Rules.Options[(int)key];
            Selectable input;
            if (opt.Max == 1)
                input = panel.AddToggleOption(tab, opt.Label, view[key] != 0,
                    v => { if (!updating) Change(key, v ? 1 : 0); }, null);
            else
            {
                var obj = panel.AddSliderOption(tab, opt.Label, view[key], opt.Min, opt.Max, opt.Default, opt.Step,
                    v => { if (!updating) Change(key, Mathf.RoundToInt(v)); },
                    SliderLabelMode.Int, "0", null);
                input = obj.GetComponentInChildren<uGUI_SnappingSlider>(true);
            }
            group.Rows.Add(content.GetChild(content.childCount - 1).gameObject);
            controls[(int)key] = input;
            input.interactable = wasEditor;
            group.Inputs.Add(input);
            // A native hover popup covers adjacent sliders. Keep the limits
            // under the value so they also work with a controller.
            var detail = Line("BZHelp " + key, 26);
            var explanation = Caption(detail, template, opt.Description, false);
            if (opt.Max > 1)
            {
                var limits = Caption(detail, template, opt.Limits, false);
                limits.alignment = TextAlignmentOptions.MidlineRight;
                limits.rectTransform.anchorMin = Vector2.right;
                limits.rectTransform.offsetMin = new Vector2(-255, 0);
                explanation.rectTransform.offsetMax = new Vector2(-262, 0);
            }
            group.Rows.Add(detail);
        }

        [HarmonyPostfix, HarmonyPriority(Priority.First)]
        private static void Postfix(uGUI_OptionsPanel __instance)
        {
            sections.Clear();
            Array.Clear(controls, 0, controls.Length);
            visible = false;
            wasEditor = CanEdit;
            displayed = wasEditor ? local : Current;
            int tab = ModsTab(__instance);
            var pane = __instance.panesContainer.GetChild(tab);
            var inner = Utils.FindChild(pane.gameObject, "Content");
            content = (RectTransform)(inner ? inner.transform : pane);
            int start = content.childCount;
            var template = __instance.headingPrefab.GetComponentInChildren<TextMeshProUGUI>(true);
            status = Caption(Line("BZHostRules", 36), template, "", false);
            ShowStatus();
            // Always construct the read-only rows while waiting for the first
            // snapshot so that arriving host rules don't require reopening Options.
            var view = displayed ?? Rules.Default;
            for (int i = 0; i < Rules.Sections.Length; i++)
            {
                var keys = Rules.Sections[i].Keys.Where(Available).ToArray();
                if (keys.Length == 0) continue;
                var group = Heading(__instance, template, i);
                sections.Add(group);
#if COOP
                if (i == 0) SteamJoin.ListFriends((name, join) =>
                {
                    __instance.AddButton(tab, name, () => join());
                    var row = content.GetChild(content.childCount - 1).gameObject;
                    group.Rows.Add(row);
                    group.Inputs.Add(row.GetComponentInChildren<Button>(true));
                });
#endif
                foreach (var key in keys) AddSetting(__instance, tab, group, key, view, template);
                group.Show(expanded[i]);
            }
            // If another plugin created Mods first, keep its existing rows together.
            for (int i = content.childCount - start - 1; start > 0 && i >= 0; --i)
                content.GetChild(content.childCount - 1).SetAsFirstSibling();
            if (sections.Count != 0) First(__instance, tab, sections[0].Button);
            LinkVisible();
        }

        private static void ShowStatus()
        {
            status.transform.parent.gameObject.SetActive(!wasEditor);
            status.text = displayed == null ? "Waiting for host settings…" : "Only the host can change these settings.";
        }

        internal static void Refresh()
        {
            if (!content || !status) return;
            if (!content.gameObject.activeInHierarchy) { visible = false; return; }
            bool edit = CanEdit;
            var view = edit ? local : Current;
            if (visible && ReferenceEquals(view, displayed) && wasEditor == edit) return;
            updating = true;
            try
            {
                displayed = view;
                wasEditor = edit;
                ShowStatus();
                for (int i = 0; i < controls.Length; ++i)
                {
                    var input = controls[i];
                    if (!input) continue;
                    input.interactable = edit;
                    if (view == null) continue;
                    if (input is Slider slider) slider.value = view[(Key)i];
                    if (input is Toggle toggle) toggle.isOn = view[(Key)i] != 0;
                }
                LinkVisible();
                visible = true;
            }
            finally { updating = false; }
        }
    }
}
