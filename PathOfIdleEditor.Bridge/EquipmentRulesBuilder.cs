using System;
using System.Collections.Generic;

namespace PathOfIdleEditor;

// 装备词条规则构建的共享辅助方法：装备生成与（曾经的角色身上装备）规则读取都从这里复用。
// 这些限制全部由当前游戏表与原生方法实时计算，桌面端不维护规则副本。
internal static partial class GameEditorService
{
    // 只统计存档中真实存在的词条档位；装备品级表的计数可能低于旧存档或升级后的实际数量。
    private static Dictionary<int, int> CountAffixesByQuality(
        Il2CppSystem.Collections.Generic.List<SaveAffixData>? affixList)
    {
        var counts = new Dictionary<int, int>();
        for (var index = 0; affixList != null && index < affixList.Count; index++)
        {
            var affix = affixList[index];
            if (affix == null)
                continue;
            counts.TryGetValue(affix.quality, out var count);
            counts[affix.quality] = count + 1;
        }
        return counts;
    }

    private static string GetAffixQualityName(
        Il2CppSystem.Collections.Generic.Dictionary<int, TAffixQuality> qualityTable,
        int quality) => qualityTable.ContainsKey(quality) && qualityTable[quality] != null
            ? qualityTable[quality].name
            : $"词条档位 {quality}";

    // 词条等级上限、开孔等级和孔位选项只由当前游戏等级表与常量决定，制作和改词条共用同一套规则。
    private static EquipmentRules CreateEquipmentRulesBase(int level)
    {
        var levelData = TEquipLevel.create()[level];
        return new EquipmentRules
        {
            MaximumAffixLevel = Math.Max(1, levelData.affixMaxLevel),
            SocketLevelRequirement = TConstant.equipSlotLevel,
            CanAddSockets = level >= TConstant.equipSlotLevel,
            AllowedSocketCounts = GetAllowedSocketCounts(level),
            AllowedSocketTypes = new List<RuleOption>
            {
                new() { Value = (int)ERuneSlotType.atk, Name = "攻击槽" },
                new() { Value = (int)ERuneSlotType.def, Name = "防御槽" }
            }
        };
    }

    // 套装、传奇等装备可能带有品级表计数之外的固定词条；已有装备同样以存档实例为准保留，
    // 否则读取时会把自己原有的词条判成非法，用户也无法删除它们。
    private static void AddObservedAffixQualityLimits(
        EquipmentRules rules,
        Il2CppSystem.Collections.Generic.Dictionary<int, TAffixQuality> qualityTable,
        Dictionary<int, int> observedCounts)
    {
        foreach (var pair in observedCounts)
        {
            rules.AffixQualityLimits.TryGetValue(pair.Key, out var configuredCount);
            AddAffixQualityLimit(rules, qualityTable, pair.Key, Math.Max(configuredCount, pair.Value));
        }
    }

    // 神话品级必须读取专用模板上的 legendAffixArr，并把固定词条数加入该类别的数量上限。
    private static void AddSpecialAffixQualityLimit(
        EquipmentRules rules,
        Il2CppSystem.Collections.Generic.Dictionary<int, TAffixQuality> qualityTable,
        int equipmentQuality,
        int specialAffixCount)
    {
        if (specialAffixCount <= 0)
            return;
        rules.AffixQualityLimits.TryGetValue(equipmentQuality, out var configuredCount);
        AddAffixQualityLimit(rules, qualityTable, equipmentQuality, Math.Max(configuredCount, specialAffixCount));
    }

    private static void FinalizeAffixQualityLimits(EquipmentRules rules)
    {
        foreach (var limit in rules.AffixQualityLimits.Values)
            rules.MaximumAffixCount += limit;
    }

    // 按实际数量大于 0 的词条档位读取原生池与专属词条倍率；返回的池供去重与倍率查询使用。
    private static Dictionary<(int Id, int Quality), SAffixInfo> BuildAffixCatalog(
        EquipmentRules rules,
        TEquip effectiveTemplate,
        int level,
        Il2CppSystem.Collections.Generic.Dictionary<int, TAffix> affixTable,
        Il2CppSystem.Collections.Generic.Dictionary<int, TAffixQuality> affixQualityTable,
        Dictionary<(int Id, int Quality), float> specialAffixes)
    {
        var poolByKey = BuildAffixPoolMap(effectiveTemplate, level, rules.AffixQualityLimits.Keys);
        var allowedAffixKeys = new HashSet<(int Id, int Quality)>();
        foreach (var pair in poolByKey)
        {
            if (!affixTable.ContainsKey(pair.Key.Id))
                continue;
            var affix = affixTable[pair.Key.Id];
            var qualityName = GetAffixQualityName(affixQualityTable, pair.Key.Quality);
            rules.AffixQualityNames[pair.Key.Quality] = qualityName;
            rules.AllowedAffixes.Add(new AffixOption
            {
                Id = affix.id,
                // 同一基础词条可由不同档位的原生池生成，类别必须使用查询池的档位。
                Quality = pair.Key.Quality,
                QualityName = qualityName,
                Name = GetAffixName(affix),
                ValueRanges = BuildAffixValueRanges(affix, pair.Key.Quality, pair.Value.Rate,
                    rules.MaximumAffixLevel)
            });
            allowedAffixKeys.Add(pair.Key);
        }
        foreach (var pair in specialAffixes)
        {
            if (!affixTable.ContainsKey(pair.Key.Id))
                continue;
            var affix = affixTable[pair.Key.Id];
            var qualityName = GetAffixQualityName(affixQualityTable, pair.Key.Quality);
            rules.AffixQualityNames[pair.Key.Quality] = qualityName;
            if (!allowedAffixKeys.Add(pair.Key))
                continue;
            rules.AllowedAffixes.Add(new AffixOption
            {
                Id = affix.id,
                Quality = pair.Key.Quality,
                QualityName = qualityName,
                Name = GetAffixName(affix),
                ValueRanges = BuildAffixValueRanges(affix, pair.Key.Quality, pair.Value,
                    rules.MaximumAffixLevel)
            });
        }
        return poolByKey;
    }

    // 固定词条不一定属于随机池，仍应允许用户删除后重新添加。
    private static void EnsureFixedAffixOptions(EquipmentRules rules)
    {
        var allowedAffixKeys = new HashSet<(int Id, int Quality)>();
        foreach (var option in rules.AllowedAffixes)
            allowedAffixKeys.Add((option.Id, option.Quality));
        foreach (var generated in rules.GeneratedAffixes)
        {
            if (!allowedAffixKeys.Add((generated.Id, generated.Quality)))
                continue;
            rules.AllowedAffixes.Add(new AffixOption
            {
                Id = generated.Id,
                Quality = generated.Quality,
                QualityName = generated.QualityName,
                Name = generated.Name
            });
        }
    }

    // 范围仅用于数值选择；默认保留空值，在最终生成时使用游戏原生随机。
    private static void ApplyGeneratedAffixValueRanges(EquipmentRules rules)
    {
        foreach (var generated in rules.GeneratedAffixes)
            foreach (var option in rules.AllowedAffixes)
                if (option.Id == generated.Id && option.Quality == generated.Quality)
                {
                    generated.ValueRanges = new List<AffixValueRange>(option.ValueRanges);
                    break;
                }
    }

}
