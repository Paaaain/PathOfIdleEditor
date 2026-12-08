using System.Collections.Generic;
using System.Linq;

namespace PathOfIdleEditor;

internal static class TalentPresentationService
{
    internal static void Populate(EditorSnapshot snapshot)
    {
        var icons = new Dictionary<string, IconDefinition>();
        foreach (var hero in snapshot.Heroes)
        foreach (var slot in hero.TalentSlots)
        foreach (var option in slot.SkillOptions)
        {
            if (snapshot.TalentDefinitions.ContainsKey(option.TalentId))
                continue;
            // 图鉴对象只用于展示，不创建战斗技能或把专精效果应用到角色。
            var preview = ShowTalentData.Create(option.TalentId, true);
            var iconKey = preview.iconStr;
            if (string.IsNullOrWhiteSpace(iconKey))
                iconKey = preview.tTalentData?.icon ?? "";
            if (!icons.TryGetValue(iconKey, out var icon))
            {
                icon = GameIconService.Read(iconKey);
                icons.Add(iconKey, icon);
            }
            var lines = new List<string>();
            if (preview.tSkillInfoData != null)
            {
                lines.Add(preview.tSkillInfoData.des ?? "");
                lines.Add(preview.GetWeaponDes());
                lines.Add(preview.GetSkillCostDes());
                lines.Add(preview.GetSkillCdDes());
                lines.Add(preview.GetSkillCastDisDes());
            }
            if (preview.tMasteryData != null)
            {
                preview.CreateAffixList();
                for (var index = 0; preview.affixList != null && index < preview.affixList.Count; index++)
                    if (preview.affixList[index] != null)
                        lines.Add(preview.affixList[index].GetDesc());
            }
            var description = string.Join("\n", lines.Where(line => !string.IsNullOrWhiteSpace(line)));
            description = GameIconService.CleanDescription(description);
            snapshot.TalentDefinitions.Add(option.TalentId, new TalentDefinition
            {
                IconKey = iconKey,
                IconBase64 = icon.IconBase64,
                IconWarning = icon.IconWarning,
                Description = string.IsNullOrWhiteSpace(description) ? "当前游戏未提供图鉴说明。" : description
            });
        }
    }
}
