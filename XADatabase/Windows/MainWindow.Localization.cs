using System.Numerics;
using Dalamud.Bindings.ImGui;
using XADatabase.Localization;

namespace XADatabase.Windows;

public partial class MainWindow
{
    private void DrawLanguageSection()
    {
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.4f, 0.8f, 1.0f, 1.0f), UiLocale.Get("SA4FE65264EF7DBB3"));
        ImGui.Spacing();
        UiLocale.DrawLanguageSelector("XADatabaseUiLanguage", plugin.Configuration);
        ImGui.TextWrapped(UiLocale.Get("S5524E59B92D9ADCD"));
    }
}
