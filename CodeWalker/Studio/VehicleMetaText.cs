using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CodeWalker.GameFiles;
using CodeWalker.World;

namespace CodeWalker.Studio
{
    /// <summary>Plain-text, read-only summary of the meta records behind the current vehicle and the chosen mods (Stage 1 has no editing).</summary>
    public static class VehicleMetaText
    {
        public static string Build(Vehicle vehicle, VehicleMods mods, IReadOnlyList<string> hiddenStockParts)
        {
            var sb = new StringBuilder();
            if (vehicle == null) return "Машина не выбрана.";

            sb.AppendLine("Модель: " + vehicle.Name + (string.IsNullOrEmpty(vehicle.DisplayName) ? "" : "  (" + (vehicle.DisplayMake + " " + vehicle.DisplayName).Trim() + ")"));
            var vid = vehicle.InitData;
            if (vid == null)
            {
                sb.AppendLine("нет меты для этой модели");
                return sb.ToString();
            }
            sb.AppendLine("vehicles.meta: класс " + (vid.vehicleClass ?? "?") + ", тип " + vid.type + ", ID дорожных теней " + vid.handlingId);

            if (mods == null) { sb.AppendLine("Комплект модов не загружен."); return sb.ToString(); }

            if (mods.Kits.Count > 0)
            {
                sb.AppendLine();
                foreach (var kit in mods.Kits)
                {
                    sb.AppendLine("carcols: комплект " + HashName(kit.kitName) + ", id " + kit.id + ", " + kit.kitType);
                }
            }

            sb.AppendLine();
            sb.AppendLine("Выбранные моды:");
            var chosen = mods.Slots.Where(s => s.Selected != null && !s.Selected.IsStock).ToList();
            if (chosen.Count == 0) sb.AppendLine("  (стоковая)");
            foreach (var s in chosen)
            {
                var o = s.Selected;
                sb.Append("  " + s.Name + ": " + o.ModelName);
                sb.Append("   кость: " + (string.IsNullOrEmpty(o.BoneName) ? "—" : o.BoneName));
                sb.Append(o.IsExternal ? "   (отдельный .yft)" : "   (в этом .yft)");
                if (o.Drawable == null) sb.Append("   [модель не найдена]");
                sb.AppendLine();
                if (o.TurnOffBones != null && o.TurnOffBones.Count > 0) sb.AppendLine("      turnOffBones: " + string.Join(", ", o.TurnOffBones));
            }

            sb.AppendLine();
            sb.AppendLine("Скрытые стоковые части:");
            if (hiddenStockParts == null || hiddenStockParts.Count == 0) sb.AppendLine("  (нет)");
            else
            {
                foreach (var part in hiddenStockParts)
                {
                    var cause = chosen.Where(s => s.Selected.TurnOffBones != null && s.Selected.TurnOffBones.Contains(part, StringComparer.OrdinalIgnoreCase))
                                      .Select(s => s.Selected.ModelName + " (" + s.Name + ")").ToList();
                    sb.AppendLine("  " + part + VehicleParts.StockPartNote(vehicle, part) + " ← " + (cause.Count > 0 ? string.Join(", ", cause) : "?"));
                }
            }

            if (mods.Warnings.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Предупреждения:");
                foreach (var w in mods.Warnings) sb.AppendLine("  " + w);
            }
            return sb.ToString();
        }

        private static string HashName(MetaHash h)
        {
            var s = JenkIndex.TryGetString(h);
            return string.IsNullOrEmpty(s) ? "0x" + h.Hash.ToString("X8") : s;
        }
    }
}
