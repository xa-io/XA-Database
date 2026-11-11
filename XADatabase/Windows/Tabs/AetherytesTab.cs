using XADatabase.Localization;
using System.Globalization;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using XADatabase.Collectors;
using XADatabase.Models;

namespace XADatabase.Windows;

public partial class MainWindow
{
    private string aetheryteFilter = string.Empty;
    private bool showUncollectedAetherytes;

    private void DrawAetheryteProgress()
    {
        if (!UiNative.CollapsingHeader(UiLocale.Native("S434D23BB463022E3"), ImGuiTreeNodeFlags.DefaultOpen))
            return;

        ImGui.SetNextItemWidth(Scale(280f));
        ImGui.InputTextWithHint("##AetheryteFilter", UiLocale.Get("S135F5F742AD0DE08"), ref aetheryteFilter, 160);
        ImGui.SameLine();
        UiNative.Checkbox(UiLocale.Native("S10B089FB5D57BE1E"), ref showUncollectedAetherytes);

        var catalog = AetheryteCatalogProvider.GetCatalog(plugin.Services.DataManager);
        var view = AetheryteCatalog.BuildView(cachedAetherytes, catalog.Destinations,
            showUncollectedAetherytes, aetheryteFilter);

        if (view.IsKnown)
        {
            ImGui.TextUnformatted(UiLocale.FormatKey("S12EED28D13D514EF", view.CollectedCatalogIds, view.CatalogTotal, view.ObservedDestinations));
            ImGui.TextDisabled(UiLocale.FormatKey("S8C957B615C000EC7", cachedAetherytes.CapturedUtc));
        }
        else
        {
            ImGui.TextUnformatted(UiLocale.FormatKey("SB3F76A175A725BD3", view.CatalogTotal));
            ImGui.TextDisabled(UiLocale.Get("S04143C88F08C8755"));
        }

        if (!string.IsNullOrEmpty(catalog.Error))
            ImGui.TextDisabled(UiLocale.Get("S37E9D404C73CC84F"));

        using (var table = ImRaii.Table("AetherytesTable", 5,
            ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY, ScaledVector(0f, 220f)))
        {
            if (table.Success)
            {
                UiNative.TableSetupColumn(UiLocale.Native("S3843971DCFDEE508"), ImGuiTableColumnFlags.WidthFixed, Scale(55f));
                UiNative.TableSetupColumn(UiLocale.Native("S293D404A500F5F9A"), ImGuiTableColumnFlags.WidthStretch);
                UiNative.TableSetupColumn(UiLocale.Native("SA8A06E4A5695553C"), ImGuiTableColumnFlags.WidthStretch);
                UiNative.TableSetupColumn(UiLocale.Native("S15B61974B2707A7B"), ImGuiTableColumnFlags.WidthStretch);
                UiNative.TableSetupColumn(UiLocale.Native("S920E413C7D411B61"), ImGuiTableColumnFlags.WidthFixed, Scale(100f));
                ImGui.TableSetupScrollFreeze(0, 1);
                UiNative.TableHeadersRow();
                foreach (var row in view.Rows)
                {
                    var entry = row.Destination;
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(entry.AetheryteId.ToString(CultureInfo.InvariantCulture));
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(entry.Name);
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(entry.TerritoryName);
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(AetheryteData.FormatLocationDisplay(entry));
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(UiLocale.T(row.Status.ToString()));
                }
            }
        }
        ImGui.Spacing();
    }
}
