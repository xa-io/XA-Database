using System;
using System.Linq;
using Dalamud.Bindings.ImGui;

namespace XADatabase.Localization;

internal static partial class UiLocale
{
    internal static float LanguageSelectorWidth(Configuration configuration)
    {
        var selected = Languages.First(item => item.Code == Normalize(configuration.UiLanguage));
        var minimum = ImGui.CalcTextSize(selected.Name).X + ImGui.GetFrameHeight() + ImGui.GetStyle().FramePadding.X * 2;
        return MathF.Max(minimum, ImGui.GetFontSize() * 9);
    }

    internal static bool DrawLanguageSelector(string id, Configuration configuration, bool showLabel = false)
    {
        if (showLabel)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(Get("SA4FE65264EF7DBB3"));
            ImGui.SameLine();
        }

        var saved = Normalize(configuration.UiLanguage);
        var selected = Languages.First(item => item.Code == saved);
        ImGui.SetNextItemWidth(LanguageSelectorWidth(configuration));
        var changed = false;
        if (ImGui.BeginCombo("##" + id, selected.Name))
        {
            try
            {
                foreach (var language in Languages)
                {
                    var catalog = Load(language.Code);
                    var unavailable = catalog.Error != null;
                    ImGui.PushID(language.Code);
                    ImGui.BeginDisabled(unavailable);
                    try
                    {
                        if (ImGui.Selectable(language.Name, language.Code == saved))
                            changed = SetLanguage(configuration, language.Code);
                        if (language.Code == saved)
                            ImGui.SetItemDefaultFocus();
                    }
                    finally
                    {
                        ImGui.EndDisabled();
                        ImGui.PopID();
                    }
                    if (unavailable && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        ImGui.SetTooltip(Get(catalog.Missing ? "S530273ED78BF860C" : "S23E2B385F87CB62C"));
                }
            }
            finally
            {
                ImGui.EndCombo();
            }
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Get("SA4FE65264EF7DBB3"));
        return changed;
    }

}
