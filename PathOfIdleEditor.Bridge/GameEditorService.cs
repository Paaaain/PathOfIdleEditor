using System;
using System.Collections.Generic;

namespace PathOfIdleEditor;

internal static class GameEditorService
{
    // 制作装备的等级上限；游戏表中高于该等级的档位不提供给编辑器。
    private const int EquipmentCraftLevelCap = 100;
    private const int EquipmentManualSocketCap = 3;

    internal static EditorSnapshot GetSnapshot()
    {
        var lord = GetLord();
        var snapshot = new EditorSnapshot();

        // 每次连接都重新读取游戏表，游戏更新后无需同步维护桌面端的等级和品级常量。
        var qualityTable = TEquipQuality.create();
        foreach (var pair in qualityTable)
            snapshot.EquipmentQualities.Add(new RuleOption { Value = pair.Key, Name = pair.Value?.name ?? $"品级 {pair.Key}" });
        snapshot.EquipmentQualities.Sort((a, b) => a.Value.CompareTo(b.Value));

        var levelTable = TEquipLevel.create();
        foreach (var pair in levelTable)
            if (pair.Key <= EquipmentCraftLevelCap)
                snapshot.EquipmentLevels.Add(pair.Key);
        snapshot.EquipmentLevels.Sort();

        // 0 表示未赐福，其余合法等级完全来自当前游戏的赐福等级表。
        snapshot.BlessingLevels.Add(0);
        foreach (var pair in THeroBlessLevel.create())
            if (!snapshot.BlessingLevels.Contains(pair.Key)) snapshot.BlessingLevels.Add(pair.Key);
        snapshot.BlessingLevels.Sort();

        // 角色品级选项直接来自当前游戏表，名称和可用品级会随版本更新。
        foreach (var pair in THeroQuality.create())
            if (pair.Value != null)
                snapshot.HeroQualities.Add(new RuleOption
                {
                    Value = pair.Key,
                    Name = pair.Value.name ?? $"品级 {pair.Key}"
                });
        snapshot.HeroQualities.Sort((a, b) => a.Value.CompareTo(b.Value));

        var partTable = TEquipPart.create();
        var setTable = TEquipSets.create();
        var jobTable = THeroJob.create();
        var templates = TEquip.create();
        var maximumHeroLevel = GetMaximumHeroLevel();

        foreach (var pair in templates)
        {
            var value = pair.Value;
            if (value == null)
                continue;
            var set = value.setsId > 0 && setTable.ContainsKey(value.setsId) ? setTable[value.setsId] : null;
            var jobId = set != null && set.jobId > 0 ? set.jobId : value.jobId;
            snapshot.EquipmentTemplates.Add(new EquipmentTemplate
            {
                IconKey = value.icon ?? "",
                Description = GameIconService.CleanDescription(value.des),
                Id = value.id,
                Name = value.name ?? $"装备 {value.id}",
                Part = value.part,
                PartName = partTable.ContainsKey(value.part) ? partTable[value.part].name : $"部位 {value.part}",
                BaseQuality = value.baseQuality,
                JobId = jobId,
                JobName = jobId == 0 ? "通用" : jobTable.ContainsKey(jobId) ? jobTable[jobId].name : $"职业 {jobId}",
                SetId = value.setsId,
                SetName = set?.name ?? (value.setsId > 0 ? $"套装 {value.setsId}" : ""),
                AllowedQualities = GetAllowedQualities(value, snapshot.EquipmentQualities)
            });
            GameIconService.Add(snapshot.Icons, value.icon ?? "");
        }
        snapshot.EquipmentTemplates.Sort((a, b) => a.Id.CompareTo(b.Id));

        for (var i = 0; i < lord.heroFieldList.Count; i++)
        {
            var hero = lord.heroFieldList[i]?.heroData;
            if (hero?.saveHeroData != null)
                snapshot.Heroes.Add(CreateHeroEdit(hero, maximumHeroLevel));
        }
        snapshot.Inventory = GetInventorySnapshot(lord);
        snapshot.Lord = CreateLordEdit(lord);
        TalentPresentationService.Populate(snapshot);
        return snapshot;
    }

    private static LordEdit CreateLordEdit(LordData lord)
    {
        var lordLevels = TLordLevel.create();
        var jobLevels = TJobLevel.create();
        var maximumLordLevel = GetMaximumTableKey(lordLevels, "崇拜者等级");
        var maximumJobLevel = GetMaximumTableKey(jobLevels, "魔偶等级");
        var result = new LordEdit
        {
            Level = lord.saveLordData.level,
            MaximumLevel = maximumLordLevel
        };
        foreach (var pair in jobLevels)
        {
            if (pair.Value == null)
                continue;
            result.JobLevelRules.Add(new LordJobLevelRule
            {
                Level = pair.Key,
                RequiredLordLevel = GetRequiredLordLevel(pair.Key, jobLevels),
                // TJobLevel.totalAttr 是从该级升到下一级时新增的点数，不是当前等级总点数。
                TotalAttributePoints = GetCumulativeLordJobAttributeTotal(pair.Key, jobLevels),
                TalentPoints = pair.Value.talentPoint,
                MasteryLevelCap = pair.Value.masteryMaxLevel
            });
        }
        result.JobLevelRules.Sort((a, b) => a.Level.CompareTo(b.Level));
        foreach (var pair in lord.jobDic)
        {
            var runtime = pair.Value;
            var save = runtime?.saveLordJobData;
            if (runtime == null || save == null)
                continue;
            if (!jobLevels.ContainsKey(save.level) || jobLevels[save.level] == null)
                throw new InvalidOperationException($"魔偶等级 {save.level} 不存在于当前游戏等级表中。");
            var edit = new LordJobEdit
            {
                IconKey = runtime.tHeroJobData?.toyHead ?? "",
                PortraitKey = runtime.tHeroJobData?.toy ?? "",
                JobId = save.jobId,
                JobName = runtime.tHeroJobData?.name ?? $"职业 {save.jobId}",
                Level = save.level,
                MaximumLevel = maximumJobLevel,
                RequiredLordLevel = GetRequiredLordLevel(save.level, jobLevels),
                Strength = ReadLordJobAttribute(runtime, EAttrType.STR),
                Dexterity = ReadLordJobAttribute(runtime, EAttrType.DEX),
                Intelligence = ReadLordJobAttribute(runtime, EAttrType.INT)
            };
            foreach (var rule in result.JobLevelRules)
                edit.AttributeRules.Add(CreateLordJobAttributeRule(runtime, rule, jobLevels));
            ApplyLordJobAttributeRule(edit, edit.AttributeRules.Find(item => item.Level == edit.Level));
            result.Jobs.Add(edit);
            GameIconService.Add(result.Icons, edit.PortraitKey, 256);
            GameIconService.Add(result.Icons, edit.IconKey);
        }
        result.Jobs.Sort((a, b) => a.JobId.CompareTo(b.JobId));
        return result;
    }

    internal static EditorResponse UpdateLord(LordEdit edit)
    {
        var lord = GetLord();
        var lordLevels = TLordLevel.create();
        var jobLevels = TJobLevel.create();
        if (!lordLevels.ContainsKey(edit.Level))
            throw new InvalidOperationException($"崇拜者等级 {edit.Level} 不存在于当前游戏等级表中。");

        // 只校验和写入实际发生变化的职业；单独修改崇拜者等级时不能重写六个魔偶。
        var validated = new List<(LordJobData Runtime, LordJobEdit Request, TJobLevel Rule)>();
        var seenJobs = new HashSet<int>();
        foreach (var request in edit.Jobs)
        {
            if (!seenJobs.Add(request.JobId))
                throw new InvalidOperationException($"职业 {request.JobId} 重复出现，请刷新后重试。");
            if (!lord.jobDic.ContainsKey(request.JobId))
                throw new InvalidOperationException($"职业 {request.JobId} 已不存在，请刷新游戏数据。");
            var runtime = lord.jobDic[request.JobId];
            var currentSave = runtime.saveLordJobData;
            var jobChanged = request.Level != currentSave.level ||
                request.Strength != ReadLordJobAttribute(runtime, EAttrType.STR) ||
                request.Dexterity != ReadLordJobAttribute(runtime, EAttrType.DEX) ||
                request.Intelligence != ReadLordJobAttribute(runtime, EAttrType.INT);
            if (!jobChanged)
                continue;
            if (!jobLevels.ContainsKey(request.Level))
                throw new InvalidOperationException($"“{request.JobName}”的魔偶等级 {request.Level} 不存在于当前游戏等级表中。");
            var requiredLordLevel = GetRequiredLordLevel(request.Level, jobLevels);
            if (edit.Level < requiredLordLevel)
                throw new InvalidOperationException($"“{request.JobName}”升到 {request.Level} 级要求崇拜者至少 {requiredLordLevel} 级。");
            var rule = jobLevels[request.Level];
            var attributeRule = CreateLordJobAttributeRule(runtime, new LordJobLevelRule
            {
                Level = request.Level,
                TotalAttributePoints = GetCumulativeLordJobAttributeTotal(request.Level, jobLevels)
            }, jobLevels);
            ValidateLordJobAttribute(request.JobName, "力量", request.Strength, attributeRule.StrengthMinimum, attributeRule.StrengthMaximum);
            ValidateLordJobAttribute(request.JobName, "敏捷", request.Dexterity, attributeRule.DexterityMinimum, attributeRule.DexterityMaximum);
            ValidateLordJobAttribute(request.JobName, "智力", request.Intelligence, attributeRule.IntelligenceMinimum, attributeRule.IntelligenceMaximum);
            var attributeTotal = request.Strength + request.Dexterity + request.Intelligence;
            if (attributeTotal != attributeRule.TotalAttributePoints)
                throw new InvalidOperationException($"“{request.JobName}”{request.Level} 级的力量、敏捷、智力累计总和必须为 {attributeRule.TotalAttributePoints}，当前为 {attributeTotal}。");

            validated.Add((runtime, request, rule));
        }
        lord.saveLordData.level = edit.Level;
        lord.saveLordData.exp = 0;
        lord.tLordLevelData = lordLevels[edit.Level];
        foreach (var entry in validated)
        {
            var runtime = entry.Runtime;
            var save = runtime.saveLordJobData;
            var previousLevel = save.level;
            var previousRule = runtime.tJobLevelData;
            var appliedNewAttributes = false;
            try
            {
                runtime.RemoveJobAttrUp();
                save.level = entry.Request.Level;
                runtime.tJobLevelData = entry.Rule;
                // 固定成长由 Init 重建；旧版 attrUpDic 可能为空，不再读写。
                runtime.Init();
                runtime.AddJobAttrUp();
                appliedNewAttributes = true;
                lord.RefreshJobTalentBonuses(save.jobId);
            }
            catch (Exception exception)
            {
                // 原生更新失败时撤销新加成，再重建修改前的等级与加成。
                if (appliedNewAttributes)
                    runtime.RemoveJobAttrUp();
                save.level = previousLevel;
                runtime.tJobLevelData = previousRule;
                runtime.Init();
                runtime.AddJobAttrUp();
                lord.RefreshJobTalentBonuses(save.jobId);
                throw new InvalidOperationException($"“{entry.Request.JobName}”更新失败，修改已回滚：{exception.Message}", exception);
            }
        }
        SaveNow();
        return new EditorResponse
        {
            Success = true,
            Message = validated.Count == 0
                ? $"已保存崇拜者等级 {edit.Level}；六个职业魔偶未被改写。"
                : $"已保存崇拜者等级 {edit.Level}，并更新 {validated.Count} 个职业魔偶。",
            Lord = CreateLordEdit(lord)
        };
    }

    private static int GetRequiredLordLevel(
        int jobLevel,
        Il2CppSystem.Collections.Generic.Dictionary<int, TJobLevel> jobLevels)
    {
        if (jobLevel <= 1)
            return 1;
        return jobLevels.ContainsKey(jobLevel - 1) ? Math.Max(1, jobLevels[jobLevel - 1].lordLevel) : 1;
    }

    private static int GetCumulativeLordJobAttributeTotal(
        int level,
        Il2CppSystem.Collections.Generic.Dictionary<int, TJobLevel> jobLevels)
    {
        var total = 0;
        // 等级 N 的总加成由 1->2、2->3……N-1->N 的升级奖励累计而成。
        foreach (var pair in jobLevels)
            if (pair.Value != null && pair.Key < level)
                total += Math.Max(0, pair.Value.totalAttr);
        return total;
    }

    private static int GetMaximumTableKey<T>(Il2CppSystem.Collections.Generic.Dictionary<int, T> table, string tableName)
    {
        var maximum = 0;
        foreach (var pair in table) maximum = Math.Max(maximum, pair.Key);
        if (maximum <= 0)
            throw new InvalidOperationException($"当前游戏的{tableName}表为空。");
        return maximum;
    }

    private static int ReadLordJobAttribute(LordJobData runtime, EAttrType type)
    {
        foreach (var attribute in runtime.attrUpList)
            if (attribute != null && attribute.type == type)
                return attribute.value;
        return 0;
    }

    private static LordJobAttributeRule CreateLordJobAttributeRule(
        LordJobData runtime,
        LordJobLevelRule levelRule,
        Il2CppSystem.Collections.Generic.Dictionary<int, TJobLevel> jobLevels)
    {
        if (!jobLevels.ContainsKey(levelRule.Level) || jobLevels[levelRule.Level] == null)
            throw new InvalidOperationException($"魔偶等级 {levelRule.Level} 不存在于当前游戏等级表中。");
        // 当前游戏按职业比例计算固定成长；使用独立对象预览，不能改动真实魔偶或存档。
        var preview = new LordJobData
        {
            saveLordJobData = new SaveLordJobData { level = levelRule.Level },
            tHeroJobData = runtime.tHeroJobData,
            tJobLevelData = jobLevels[levelRule.Level],
            attrUpList = new Il2CppSystem.Collections.Generic.List<AttrMinData>(),
            levelGrowthList = new Il2CppSystem.Collections.Generic.List<AttrMinData>()
        };
        preview.RebuildAttributeBonuses();
        var strength = ReadLordJobAttribute(preview, EAttrType.STR);
        var dexterity = ReadLordJobAttribute(preview, EAttrType.DEX);
        var intelligence = ReadLordJobAttribute(preview, EAttrType.INT);
        return new LordJobAttributeRule
        {
            Level = levelRule.Level,
            TotalAttributePoints = strength + dexterity + intelligence,
            StrengthMinimum = strength,
            StrengthMaximum = strength,
            DexterityMinimum = dexterity,
            DexterityMaximum = dexterity,
            IntelligenceMinimum = intelligence,
            IntelligenceMaximum = intelligence
        };
    }

    private static void ApplyLordJobAttributeRule(LordJobEdit edit, LordJobAttributeRule? rule)
    {
        if (rule == null)
            return;
        edit.TotalAttributePoints = rule.TotalAttributePoints;
        edit.StrengthMinimum = rule.StrengthMinimum;
        edit.StrengthMaximum = rule.StrengthMaximum;
        edit.DexterityMinimum = rule.DexterityMinimum;
        edit.DexterityMaximum = rule.DexterityMaximum;
        edit.IntelligenceMinimum = rule.IntelligenceMinimum;
        edit.IntelligenceMaximum = rule.IntelligenceMaximum;
    }

    private static void ValidateLordJobAttribute(string jobName, string attributeName, int value, int minimum, int maximum)
    {
        if (value < minimum || value > maximum)
            throw new InvalidOperationException($"“{jobName}”的{attributeName}加成合法范围为 {minimum}-{maximum}，当前为 {value}。");
    }

    internal static InventorySnapshot GetInventorySnapshot() => GetInventorySnapshot(GetLord());

    private static InventorySnapshot GetInventorySnapshot(LordData lord)
    {
        var snapshot = new InventorySnapshot();

        // 可添加物品完全来自当前游戏表；装备由装备生成器处理，不在这里重复暴露。
        foreach (var pair in TRes.create())
            if (pair.Value != null) snapshot.AvailableItems.Add(new InventoryTemplate
            {
                Type = (int)EItemType.res, TypeName = GetItemTypeName(EItemType.res), Id = pair.Key,
                Name = pair.Value.name ?? $"资源 {pair.Key}", Quality = pair.Value.quality
            });
        var boxLevelTable = TBoxLevel.create();
        var maximumBoxLevel = Math.Max(0, Game.dataMgr?.nowVersionData?.equipBoxMaxLevel ?? 0);
        foreach (var pair in TTool.create())
        {
            var tool = pair.Value;
            if (tool == null)
                continue;
            if (tool.type == (int)EToolType.equipBox)
            {
                // 装备宝箱的 level 会直接决定开箱时使用的装备等级范围，不能统一写成 1。
                foreach (var boxLevelPair in boxLevelTable)
                {
                    if (boxLevelPair.Value == null || boxLevelPair.Key > maximumBoxLevel)
                        continue;
                    snapshot.AvailableItems.Add(new InventoryTemplate
                    {
                        Type = (int)EItemType.tool, TypeName = GetItemTypeName(EItemType.tool), Id = pair.Key,
                        Name = tool.name ?? $"工具 {pair.Key}", Quality = tool.quality, Level = boxLevelPair.Key,
                        LevelDescription = $"宝箱等级 {boxLevelPair.Key}（装备 {boxLevelPair.Value.minEquipLevel}-{boxLevelPair.Value.maxEquipLevel} 级）"
                    });
                }
            }
            else
            {
                snapshot.AvailableItems.Add(new InventoryTemplate
                {
                    Type = (int)EItemType.tool, TypeName = GetItemTypeName(EItemType.tool), Id = pair.Key,
                    Name = tool.name ?? $"工具 {pair.Key}", Quality = tool.quality, Level = 1
                });
            }
        }
        var runeQualityTable = TRuneQuality.create();
        foreach (var pair in TRune.create())
        {
            if (pair.Value == null)
                continue;
            // 原生 CreateRune 只校验品级是否存在于 TRuneQuality，并不把符文限制在 baseQuality。
            // 因此把当前游戏表中的全部合法品级交给用户选择，而不是在编辑器中硬编码范围。
            foreach (var qualityPair in runeQualityTable)
            {
                if (qualityPair.Value == null)
                    continue;
                snapshot.AvailableItems.Add(new InventoryTemplate
                {
                    Type = (int)EItemType.rune, TypeName = GetItemTypeName(EItemType.rune), Id = pair.Key,
                    Name = pair.Value.name ?? $"符文 {pair.Key}", Quality = qualityPair.Key,
                    // 符文按品级区分同一名称的候选，下拉框直接显示 TRuneQuality 名称。
                    QualityName = qualityPair.Value.name ?? $"品级 {qualityPair.Key}",
                    LevelDescription = $"品级 {qualityPair.Key} · {qualityPair.Value.name}"
                });
            }
        }
        foreach (var pair in TCurio.create())
            if (pair.Value != null) snapshot.AvailableItems.Add(new InventoryTemplate
            {
                Type = (int)EItemType.curio, TypeName = GetItemTypeName(EItemType.curio), Id = pair.Key,
                Name = pair.Value.name ?? $"奇物 {pair.Key}", Quality = pair.Value.quality
            });
        snapshot.AvailableItems.Sort((a, b) =>
        {
            var typeCompare = a.Type.CompareTo(b.Type);
            if (typeCompare != 0) return typeCompare;
            var idCompare = a.Id.CompareTo(b.Id);
            if (idCompare != 0) return idCompare;
            var qualityCompare = a.Quality.CompareTo(b.Quality);
            return qualityCompare != 0 ? qualityCompare : a.Level.CompareTo(b.Level);
        });

        // 普通背包、符文背包、奇物背包以及 5x5 道具袋是相互独立的原生容器。
        AddInventoryFields(snapshot, lord.lordBagData.GetFieldList(EItemType.res), 0, "背包");
        AddInventoryFields(snapshot, lord.lordBagData.GetFieldList(EItemType.rune), 0, "背包");
        AddInventoryFields(snapshot, lord.lordBagData.GetFieldList(EItemType.curio), 0, "背包");
        AddInventoryFields(snapshot, lord.lordWalletData.fieldList, 1, "5x5 道具袋");
        snapshot.BagItems.Sort((a, b) =>
        {
            var typeCompare = a.Type.CompareTo(b.Type);
            return typeCompare != 0 ? typeCompare : a.FieldIndex.CompareTo(b.FieldIndex);
        });
        var town = Game.dataMgr?.nowSeasonData?.townData
            ?? throw new InvalidOperationException("请先进入游戏存档。");
        var resTable = TRes.create();
        foreach (var type in new[] { EResType.gold, EResType.blood, EResType.bone })
        {
            var id = (int)type;
            if (!resTable.ContainsKey(id) || resTable[id] == null)
                throw new InvalidOperationException($"当前游戏资源表缺少资源 {id}。");
            var rule = resTable[id];
            snapshot.Currencies.Add(new CurrencyEdit
            {
                Id = id, Name = rule.name ?? $"资源 {id}", IconKey = rule.icon ?? "",
                Count = town.GetRes(type), MaximumCount = town.GetResMax(type)
            });
        }
        PopulateInventoryIcons(snapshot);
        return snapshot;
    }

    internal static EditorResponse UpdateCurrency(CurrencyEdit edit)
    {
        if (edit.Id != (int)EResType.gold && edit.Id != (int)EResType.blood && edit.Id != (int)EResType.bone)
            throw new InvalidOperationException("只允许在资源行修改金币、血液和圣骨。");
        if (edit.Count < 0)
            throw new InvalidOperationException("资源数量不能小于 0。");
        var lord = GetLord();
        var town = Game.dataMgr.nowSeasonData.townData;
        var type = (EResType)edit.Id;
        var current = town.GetRes(type);
        var maximum = town.GetResMax(type);
        if (maximum > 0 && edit.Count > maximum && edit.Count > current)
            throw new InvalidOperationException($"当前游戏允许该资源最多 {maximum}，不能增加到 {edit.Count}。");
        if (edit.Count != current)
            town.AddRes(type, checked(edit.Count - current));
        if (town.GetRes(type) != edit.Count)
            throw new InvalidOperationException("游戏未按请求设置资源数量，请刷新后查看当前数量。");
        SaveNow();
        return new EditorResponse
        {
            Success = true,
            Message = $"已将资源数量设置为 {edit.Count}。",
            Inventory = GetInventorySnapshot(lord)
        };
    }

    private static void PopulateInventoryIcons(InventorySnapshot snapshot)
    {
        var resources = TRes.create();
        var tools = TTool.create();
        var runes = TRune.create();
        var curios = TCurio.create();
        var itemQualities = TItemQuality.create();
        var runeQualities = TRuneQuality.create();
        foreach (var item in snapshot.AvailableItems)
        {
            item.QualityName = item.Type == (int)EItemType.rune
                ? runeQualities.ContainsKey(item.Quality) ? runeQualities[item.Quality].name : $"品级 {item.Quality}"
                : itemQualities.ContainsKey(item.Quality) ? itemQualities[item.Quality].name : $"品级 {item.Quality}";
            switch ((EItemType)item.Type)
            {
                case EItemType.res when resources.ContainsKey(item.Id):
                    item.IconKey = resources[item.Id].icon ?? "";
                    item.Description = resources[item.Id].des ?? "";
                    break;
                case EItemType.tool when tools.ContainsKey(item.Id):
                    item.IconKey = tools[item.Id].icon ?? "";
                    item.Description = tools[item.Id].des ?? "";
                    break;
                case EItemType.rune when runes.ContainsKey(item.Id):
                    item.IconKey = runes[item.Id].icon ?? "";
                    break;
                case EItemType.curio when curios.ContainsKey(item.Id):
                    item.IconKey = curios[item.Id].icon ?? "";
                    item.Description = curios[item.Id].des ?? "";
                    break;
            }
            item.Description = GameIconService.CleanDescription(item.Description);
            GameIconService.Add(snapshot.Icons, item.IconKey);
        }
        foreach (var item in snapshot.BagItems)
            GameIconService.Add(snapshot.Icons, item.IconKey);
        foreach (var currency in snapshot.Currencies)
            GameIconService.Add(snapshot.Icons, currency.IconKey);
    }

    internal static EditorResponse UpdateInventoryItem(InventoryItemEdit edit)
    {
        if (edit.Count < 0)
            throw new InvalidOperationException("物品数量不能小于 0。");
        var lord = GetLord();
        var type = (EItemType)edit.Type;
        if (type == EItemType.equip || !IsEditableItemType(type))
            throw new InvalidOperationException("该物品类型不能在物品编辑器中修改。");
        if (edit.Container != 0 && edit.Container != 1)
            throw new InvalidOperationException("物品存放位置无效，请刷新游戏数据后重试。");

        var fields = edit.Container == 1 ? lord.lordWalletData.fieldList : lord.lordBagData.GetFieldList(type);
        ItemFieldData? target = null;
        for (var i = 0; fields != null && i < fields.Count; i++)
        {
            var field = fields[i];
            var save = field?.itemData?.saveItemData;
            if (field?.saveItemFieldData?.index == edit.FieldIndex && save != null &&
                save.type == type && save.id == edit.Id && save.quality == edit.Quality && save.level == edit.Level)
            {
                target = field;
                break;
            }
        }
        if (target?.itemData?.saveItemData == null)
            throw new InvalidOperationException("背包物品已经发生变化，请刷新后重试。");

        var oldCount = target.itemData.saveItemData.count;
        if (edit.Count > oldCount)
        {
            if (edit.Container == 1) lord.lordWalletData.StackItem(target, edit.Count - oldCount);
            else lord.lordBagData.StackItem(target, edit.Count - oldCount);
        }
        else if (edit.Count < oldCount)
        {
            if (edit.Container == 1) lord.lordWalletData.ReduceItem(target, oldCount - edit.Count);
            else lord.lordBagData.ReduceItem(target, oldCount - edit.Count);
        }
        SaveNow();
        return new EditorResponse
        {
            Success = true,
            Message = edit.Count == 0 ? $"已从背包删除“{edit.Name}”。" : $"已把“{edit.Name}”的数量修改为 {edit.Count}。",
            Inventory = GetInventorySnapshot(lord)
        };
    }

    internal static EditorResponse AddInventoryItem(InventoryAddEdit edit)
    {
        if (edit.Count <= 0)
            throw new InvalidOperationException("增加数量必须大于 0。");
        var lord = GetLord();
        var type = (EItemType)edit.Type;
        SaveItemData? saveItem;
        string name;
        switch (type)
        {
            case EItemType.res:
            {
                var table = TRes.create();
                if (!table.ContainsKey(edit.Id)) throw new InvalidOperationException($"资源 {edit.Id} 不存在于当前游戏表中。");
                name = table[edit.Id].name;
                saveItem = SaveItemData.CreateRes(edit.Id, edit.Count);
                break;
            }
            case EItemType.tool:
            {
                var table = TTool.create();
                if (!table.ContainsKey(edit.Id)) throw new InvalidOperationException($"工具 {edit.Id} 不存在于当前游戏表中。");
                var tool = table[edit.Id];
                var level = Math.Max(1, edit.Level);
                if (tool.type == (int)EToolType.equipBox)
                {
                    var boxLevels = TBoxLevel.create();
                    var maximumLevel = Math.Max(0, Game.dataMgr?.nowVersionData?.equipBoxMaxLevel ?? 0);
                    if (!boxLevels.ContainsKey(level) || level > maximumLevel)
                        throw new InvalidOperationException($"装备宝箱等级 {level} 不存在于当前游戏版本规则中。");
                }
                name = tool.name;
                saveItem = SaveItemData.CreateTool(edit.Id, edit.Count, level);
                break;
            }
            case EItemType.rune:
            {
                var table = TRune.create();
                if (!table.ContainsKey(edit.Id)) throw new InvalidOperationException($"符文 {edit.Id} 不存在于当前游戏表中。");
                if (!TRuneQuality.create().ContainsKey(edit.Quality))
                    throw new InvalidOperationException($"符文品质 {edit.Quality} 不存在于当前游戏规则表中。");
                name = table[edit.Id].name;
                saveItem = SaveItemData.CreateRune(edit.Id, edit.Quality, edit.Count);
                break;
            }
            case EItemType.curio:
            {
                var table = TCurio.create();
                if (!table.ContainsKey(edit.Id)) throw new InvalidOperationException($"奇物 {edit.Id} 不存在于当前游戏表中。");
                name = table[edit.Id].name;
                saveItem = SaveItemData.CreateCurio(edit.Id, edit.Count);
                break;
            }
            default:
                throw new InvalidOperationException("该物品类型不能通过物品编辑器增加。");
        }
        if (saveItem == null)
            throw new InvalidOperationException("游戏原生物品生成器拒绝了当前物品。");
        // 背包物品没有“需求数量”；传 1 会让游戏把数量错误显示成“当前数量/1”。
        var item = ItemData.Create(saveItem, EItemPosType.bag, 0)
            ?? throw new InvalidOperationException("游戏创建运行时物品数据失败。");
        if (!lord.lordBagData.addItemToBag(item))
            throw new InvalidOperationException("背包空间不足，物品没有加入存档。");
        SaveNow();
        return new EditorResponse
        {
            Success = true,
            Message = $"已增加“{name}”×{edit.Count}。",
            Inventory = GetInventorySnapshot(lord)
        };
    }

    private static void AddInventoryFields(
        InventorySnapshot snapshot,
        Il2CppSystem.Collections.Generic.List<ItemFieldData> fields,
        int container,
        string containerName)
    {
        for (var i = 0; fields != null && i < fields.Count; i++)
        {
            var field = fields[i];
            var itemData = field?.itemData;
            var fieldSave = field?.saveItemFieldData;
            var save = itemData?.saveItemData;
            if (itemData == null || fieldSave == null || save == null || save.count <= 0 ||
                save.type == EItemType.equip || !IsEditableItemType(save.type))
                continue;
            snapshot.BagItems.Add(new InventoryItemEdit
            {
                IconKey = itemData.iconStr ?? "",
                Container = container,
                ContainerName = containerName,
                FieldIndex = fieldSave.index,
                Type = (int)save.type,
                TypeName = GetItemTypeName(save.type),
                Id = save.id,
                Name = itemData.GetName() ?? $"物品 {save.id}",
                Quality = save.quality,
                QualityName = GetItemQualityName(save.type, save.quality),
                Level = save.level,
                Count = save.count
            });
        }
    }

    private static string GetItemQualityName(EItemType type, int quality)
    {
        if (type == EItemType.rune)
        {
            var runeQualities = TRuneQuality.create();
            return runeQualities.ContainsKey(quality) && runeQualities[quality] != null
                ? runeQualities[quality].name : $"品级 {quality}";
        }
        var itemQualities = TItemQuality.create();
        return itemQualities.ContainsKey(quality) && itemQualities[quality] != null
            ? itemQualities[quality].name : $"品级 {quality}";
    }

    private static bool IsEditableItemType(EItemType type) =>
        type == EItemType.res || type == EItemType.tool || type == EItemType.rune || type == EItemType.curio;

    private static string GetItemTypeName(EItemType type) => type switch
    {
        EItemType.res => "资源",
        EItemType.tool => "工具",
        EItemType.rune => "符文",
        EItemType.curio => "奇物",
        _ => $"类型 {(int)type}"
    };

    internal static EquipmentRules GetEquipmentRules(EquipmentEdit edit)
    {
        var template = RequireEquipmentRequest(edit);
        var levelData = TEquipLevel.create()[edit.Level];

        // 创建未入包的预览装备，让游戏原生生成器决定该组合的默认词条和数量规则。
        var preview = SaveItemData.CreateEquip(edit.TemplateId, edit.Quality, edit.Level)
            ?? throw new InvalidOperationException("游戏原生装备生成器拒绝了当前组合。");
        // 神话生成会把基础装备 ID 切换到 upMyth 指向的专用模板；专属词条位于该模板，
        // 不能继续从下拉框中选中的基础模板读取。
        var effectiveTemplate = ResolveGeneratedEquipmentTemplate(preview, template);
        var rules = new EquipmentRules
        {
            MaximumAffixLevel = Math.Max(1, levelData.affixMaxLevel),
            SocketLevelRequirement = TConstant.equipSlotLevel,
            CanAddSockets = edit.Level >= TConstant.equipSlotLevel,
            AllowedSocketCounts = GetAllowedSocketCounts(edit.Level),
            AllowedSocketTypes = new List<RuleOption>
            {
                new() { Value = (int)ERuneSlotType.atk, Name = "攻击槽" },
                new() { Value = (int)ERuneSlotType.def, Name = "防御槽" }
            }
        };
        var equipmentLevelTable = TEquipLevel.create();
        // 游戏称该系统为“锻造”。锻造等级必须同时存在于锻造表，且基础等级加锻造等级后仍有装备等级数据。
        foreach (var pair in TEquipForge.create())
            if (equipmentLevelTable.ContainsKey(edit.Level + pair.Key))
                rules.AllowedForgeLevels.Add(pair.Key);
        rules.AllowedForgeLevels.Sort();
        if (rules.AllowedForgeLevels.Count == 0)
            throw new InvalidOperationException($"装备等级 {edit.Level} 没有可用的锻造等级。");
        var affixTable = TAffix.create();
        var affixQualityTable = TAffixQuality.create();
        var equipmentQuality = TEquipQuality.create()[edit.Quality];

        // 装备品级表明确记录精良/稀有词条数量。数量为 0 的类别不能出现在编辑器中，
        // 因此不能假设每件装备都有普通词条，也不能只依赖一次随机预览推断类别。
        AddAffixQualityLimit(rules, affixQualityTable, (int)EItemQualityType.fine,
            Math.Max(0, equipmentQuality.fineAffixCount));
        AddAffixQualityLimit(rules, affixQualityTable, (int)EItemQualityType.rare,
            Math.Max(0, equipmentQuality.rareAffixCount));

        var generatedQualityCounts = new Dictionary<int, int>();

        if (preview.affixList != null)
        {
            for (var i = 0; i < preview.affixList.Count; i++)
            {
                var affix = preview.affixList[i];
                if (affix == null)
                    continue;

                generatedQualityCounts.TryGetValue(affix.quality, out var qualityCount);
                generatedQualityCounts[affix.quality] = qualityCount + 1;
                var qualityName = affixQualityTable.ContainsKey(affix.quality)
                    ? affixQualityTable[affix.quality].name
                    : $"词条档位 {affix.quality}";
                rules.AffixQualityNames[affix.quality] = qualityName;
                rules.GeneratedAffixes.Add(new AffixEdit
                {
                    Id = affix.id,
                    Quality = affix.quality,
                    QualityName = qualityName,
                    Name = affixTable.ContainsKey(affix.id) ? GetAffixName(affixTable[affix.id]) : $"词条 {affix.id}",
                    Level = Math.Clamp(affix.level, 1, rules.MaximumAffixLevel),
                    // 编辑器默认不复用预览装备的随机值，提交时让游戏为最终装备重新随机。
                    Value = null
                });
            }
        }

        // 套装、传奇等装备可能带有品级表计数之外的固定词条；这些类别以原生结果为准保留。
        foreach (var pair in generatedQualityCounts)
        {
            rules.AffixQualityLimits.TryGetValue(pair.Key, out var configuredCount);
            AddAffixQualityLimit(rules, affixQualityTable, pair.Key, Math.Max(configuredCount, pair.Value));
        }
        // 传奇/神话专属词条由具体装备的 legendAffixArr 声明，不属于按部位查询的通用随机池。
        // 神话品级必须读取 upMyth 生成后的模板，并把固定词条数加入该类别的数量上限。
        var equipmentSpecialAffixes = BuildEquipmentSpecialAffixMap(effectiveTemplate, edit.Quality);
        if (equipmentSpecialAffixes.Count > 0)
        {
            rules.AffixQualityLimits.TryGetValue(edit.Quality, out var configuredSpecialCount);
            AddAffixQualityLimit(rules, affixQualityTable, edit.Quality,
                Math.Max(configuredSpecialCount, equipmentSpecialAffixes.Count));
        }
        foreach (var limit in rules.AffixQualityLimits.Values)
            rules.MaximumAffixCount += limit;

        // 只按实际数量大于 0 的词条档位读取原生池；稀有专属装备不会混入普通词条。
        var poolByKey = BuildAffixPoolMap(effectiveTemplate, edit.Level, rules.AffixQualityLimits.Keys);
        var allowedAffixKeys = new HashSet<(int Id, int Quality)>();
        foreach (var pair in poolByKey)
        {
            if (!affixTable.ContainsKey(pair.Key.Id))
                continue;
            var affix = affixTable[pair.Key.Id];
            var qualityName = affixQualityTable.ContainsKey(pair.Key.Quality)
                ? affixQualityTable[pair.Key.Quality].name
                : $"词条档位 {pair.Key.Quality}";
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
        foreach (var pair in equipmentSpecialAffixes)
        {
            if (!affixTable.ContainsKey(pair.Key.Id))
                continue;
            var affix = affixTable[pair.Key.Id];
            var qualityName = affixQualityTable.ContainsKey(pair.Key.Quality)
                ? affixQualityTable[pair.Key.Quality].name
                : $"词条档位 {pair.Key.Quality}";
            rules.AffixQualityNames[pair.Key.Quality] = qualityName;
            if (allowedAffixKeys.Add(pair.Key))
            {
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

            // CreateEquip 尚未构造运行时 ItemEquipData，因此可能还没有执行 AppendSpecialAffix。
            // 专属词条是模板固定内容，直接补进默认编辑行，最终提交仍走原生 SaveAffixData.Create。
            var alreadyGenerated = false;
            foreach (var generated in rules.GeneratedAffixes)
                if (generated.Id == pair.Key.Id && generated.Quality == pair.Key.Quality)
                {
                    alreadyGenerated = true;
                    break;
                }
            if (!alreadyGenerated)
                rules.GeneratedAffixes.Add(new AffixEdit
                {
                    Id = affix.id,
                    Quality = pair.Key.Quality,
                    QualityName = qualityName,
                    Name = GetAffixName(affix),
                    Level = rules.MaximumAffixLevel,
                    Value = null
                });
        }
        // 固定词条不一定属于随机池，仍应允许用户删除后重新添加。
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
        EnsureUniqueGeneratedAffixes(rules, poolByKey, equipmentSpecialAffixes);
        // 范围仅用于数值选择；默认保留空值，在最终生成时使用游戏原生随机。
        foreach (var generated in rules.GeneratedAffixes)
            foreach (var option in rules.AllowedAffixes)
                if (option.Id == generated.Id && option.Quality == generated.Quality)
                {
                    generated.ValueRanges = new List<AffixValueRange>(option.ValueRanges);
                    break;
                }
        rules.AllowedAffixes.Sort((a, b) => a.Id.CompareTo(b.Id));
        return rules;
    }

    internal static string GenerateEquipment(EquipmentEdit edit)
    {
        var lord = GetLord();
        var template = RequireEquipmentRequest(edit);
        var rules = GetEquipmentRules(edit);
        if (!rules.AllowedForgeLevels.Contains(edit.ForgeLevel))
            throw new InvalidOperationException($"锻造等级 {edit.ForgeLevel} 不适用于当前装备等级。");
        if (edit.SocketCount.HasValue && !rules.AllowedSocketCounts.Contains(edit.SocketCount.Value))
            throw new InvalidOperationException($"符文孔数量 {edit.SocketCount.Value} 不适用于当前装备品质和等级。");
        ValidateSocketTypes(edit, rules);        if (edit.Affixes.Count > rules.MaximumAffixCount)
            throw new InvalidOperationException($"当前品级最多允许 {rules.MaximumAffixCount} 条词条。");

        // 先创建保存数据，以实际生成后的模板 ID 读取神话专属词条。
        var saveItem = SaveItemData.CreateEquip(edit.TemplateId, edit.Quality, edit.Level)
            ?? throw new InvalidOperationException("游戏原生装备生成器创建失败。");
        var effectiveTemplate = ResolveGeneratedEquipmentTemplate(saveItem, template);
        var poolByKey = BuildAffixPoolMap(effectiveTemplate, edit.Level, rules.AffixQualityLimits.Keys);
        var equipmentSpecialAffixes = BuildEquipmentSpecialAffixMap(effectiveTemplate, edit.Quality);
        var affixTable = TAffix.create();
        var seen = new HashSet<int>();
        var requestedQualityCounts = new Dictionary<int, int>();
        var nativeSpecialAffixKeys = new HashSet<(int Id, int Quality)>();
        foreach (var generated in rules.GeneratedAffixes)
        {
            var generatedKey = (generated.Id, generated.Quality);
            if (!poolByKey.ContainsKey(generatedKey)) nativeSpecialAffixKeys.Add(generatedKey);
        }

        // 原生流程已建立完整装备结构，下面只替换用户明确编辑过的词条列表。
        // 在构造运行时 ItemData 前写入锻造等级，让原生初始化流程按最终装备等级重算基础属性。
        saveItem.forgeLevel = edit.ForgeLevel;
        saveItem.affixList.Clear();
        foreach (var requested in edit.Affixes)
        {
            // 即使桌面端已经过滤，桥接层仍需再次校验，防止旧客户端或手工请求绕过规则。
            if (!seen.Add(requested.Id))
                throw new InvalidOperationException($"词条 {requested.Id} 重复，游戏规则不允许重复添加同一词条。");
            var requestedKey = (requested.Id, requested.Quality);
            if (!affixTable.ContainsKey(requested.Id) ||
                (!poolByKey.ContainsKey(requestedKey) &&
                 !equipmentSpecialAffixes.ContainsKey(requestedKey) &&
                 !nativeSpecialAffixKeys.Contains(requestedKey)))
                throw new InvalidOperationException($"词条 {requested.Id} 不在当前装备、品级和等级的游戏词条池中。");
            if (requested.Level < 1 || requested.Level > rules.MaximumAffixLevel)
                throw new InvalidOperationException($"词条 {requested.Id} 的合法等级为 1-{rules.MaximumAffixLevel}。");

            // 套装装备的实例档位可能与 TAffix 中的基础档位不同，必须按用户所见的实际档位计数。
            requestedQualityCounts.TryGetValue(requested.Quality, out var requestedQualityCount);
            requestedQualityCount++;
            if (!rules.AffixQualityLimits.TryGetValue(requested.Quality, out var qualityLimit) ||
                requestedQualityCount > qualityLimit)
                throw new InvalidOperationException($"档位 {requested.Quality} 最多允许 {qualityLimit} 条词条。");
            requestedQualityCounts[requested.Quality] = requestedQualityCount;

            // 装备专属词条使用 legendAffixArr 中的原生倍率；神话特殊词条沿用游戏的特殊随机方式。
            var rate = poolByKey.TryGetValue(requestedKey, out var poolInfo)
                ? poolInfo.Rate
                : equipmentSpecialAffixes.TryGetValue(requestedKey, out var specialRate) ? specialRate : 1f;
            var saveAffix = requested.Quality == (int)EItemQualityType.myth && affixTable[requested.Id].specialType == 1
                ? SaveAffixData.Create(requested.Id, requested.Quality, requested.Level, rate, EAffixValueType.specialRandom)
                : SaveAffixData.Create(requested.Id, requested.Quality, requested.Level, rate);
            if (saveAffix == null)
                throw new InvalidOperationException($"游戏拒绝创建词条 {requested.Id}。");
            // 仅明确选择的整数覆盖原生结果；“随机”提交 null，不自行在端点之间抽样。
            if (requested.Value.HasValue)
                saveAffix.value = requested.Value.Value;
            saveItem.affixList.Add(saveAffix);
        }

        if (rules.CanAddSockets)
        {
            if (edit.SocketCount.HasValue)
                SetEquipmentSocketCount(saveItem, effectiveTemplate, edit.SocketCount.Value, edit.SocketTypes);
        }
        else
        {
            // 等级不足时固定 0 孔，避免原生随机结果带出无法打造的孔位。
            SetEquipmentSocketCount(saveItem, effectiveTemplate, 0, null);
        }

        // 第三个参数是 needCount，普通背包实例必须为 0，否则图标会显示“数量/1”。
        var item = ItemData.Create(saveItem, EItemPosType.bag, 0)
            ?? throw new InvalidOperationException("游戏创建运行时装备数据失败。");
        if (!lord.lordBagData.addItemToBag(item))
            throw new InvalidOperationException("领主背包已满，装备没有加入存档。");
        SaveNow();
        return $"已生成“{template.name}”：品级 {edit.Quality}，等级 {edit.Level}，锻造 +{edit.ForgeLevel}，{saveItem.slotCount} 个符文孔，{edit.Affixes.Count} 条词条。";
    }

    internal static string UpdateHero(HeroEdit edit)
    {
        var lord = GetLord();
        var hero = FindHero(lord, edit.UniqueId);
        if (hero.IsAdventureBusy())
            throw new InvalidOperationException("该角色正在进行冒险，请返回城镇后再修改。");
        var save = hero.saveHeroData;
        if (edit.Quality != 0 && edit.Quality != save.quality)
            throw new InvalidOperationException("角色品级已在游戏中变化，请刷新后再编辑其他属性；品级请使用单独的“应用品级并重算”按钮。");
        var heroLevelTable = THeroLevel.create();
        var maxHeroLevel = GetMaximumHeroLevel(heroLevelTable);
        if (!heroLevelTable.ContainsKey(edit.Level))
            throw new InvalidOperationException($"角色等级 {edit.Level} 不存在于当前游戏等级表中；表内上限为 {maxHeroLevel}。");
        var blessingTable = THeroBlessLevel.create();
        if (edit.BlessingLevel != 0 && !blessingTable.ContainsKey(edit.BlessingLevel))
            throw new InvalidOperationException($"赐福等级 {edit.BlessingLevel} 不存在于当前游戏规则表中。");

        var growthRules = CreateGrowthAttributeRules(hero);
        var growthByType = new Dictionary<int, GrowthAttributeEdit>();
        foreach (var growth in edit.GrowthAttributes)
        {
            if (!growthByType.TryAdd(growth.Type, growth))
                throw new InvalidOperationException($"每级属性成长类型 {growth.Type} 重复出现，请刷新数据。");
            var rule = growthRules.Find(item => item.Type == growth.Type)
                ?? throw new InvalidOperationException($"每级属性成长类型 {growth.Type} 已不在当前游戏规则中。");
            if (Math.Abs(growth.Value - MathF.Round(growth.Value)) > 0.0001f)
                throw new InvalidOperationException($"“{growth.Name}”每级成长必须是整数。");
            if (growth.Value < rule.MinimumValue || growth.Value > rule.MaximumValue)
                throw new InvalidOperationException($"“{growth.Name}”每级成长合法范围为 {rule.MinimumValue}-{rule.MaximumValue}。");
        }
        if (growthByType.Count != growthRules.Count)
            throw new InvalidOperationException("每级属性成长列表不完整，请刷新游戏数据后重试。");
        var growthTotal = 0f;
        foreach (var growth in edit.GrowthAttributes) growthTotal += growth.Value;
        var requiredGrowthTotal = hero.tHeroQualityData?.baseAttrGrow ?? 0;
        if (Math.Abs(growthTotal - requiredGrowthTotal) > 0.0001f)
            throw new InvalidOperationException($"每级属性成长总和必须为 {requiredGrowthTotal}，当前为 {growthTotal:0.###}。");

        // 提交时重新构建技能树规则，不能信任桌面端连接时缓存的等级上限和候选项。
        var currentSlots = BuildTalentSlots(hero);
        var bySlot = new Dictionary<int, TalentSlotEdit>();
        foreach (var slot in currentSlots) bySlot[slot.SlotId] = slot;
        var selectedTalentSkillIds = new HashSet<int>();
        var extraRekeys = new Dictionary<int, int>();
        var requestedExtraKeys = new HashSet<int>();
        foreach (var requested in edit.TalentSlots)
        {
            if (!bySlot.TryGetValue(requested.SlotId, out var rule))
                throw new InvalidOperationException($"技能树位置 {requested.SlotId} 已不存在，请刷新数据。");
            SkillOption? selected = null;
            foreach (var option in rule.SkillOptions)
                if (option.TalentId == requested.TalentId) { selected = option; break; }
            if (selected == null)
                throw new InvalidOperationException($"技能树位置 {requested.SlotId} 不支持天赋/技能 {requested.TalentId}。");
            if (!rule.CanChangeTalent && requested.TalentId != rule.TalentId)
                throw new InvalidOperationException($"技能树位置 {requested.SlotId} 是基础技能，游戏规则不允许修改。");
            if (requested.Level < rule.MinimumLevel || requested.Level > selected.MaximumLevel)
                throw new InvalidOperationException($"“{selected.Name}”的合法等级为 {rule.MinimumLevel}-{selected.MaximumLevel}。");
            if (rule.Category == "天赋技能" && !selectedTalentSkillIds.Add(selected.SkillId))
                throw new InvalidOperationException($"天赋技能“{selected.Name}”已经被其他天赋技能位置选择。");
            if (rule.IsAlien || rule.IsInspired)
            {
                if (!requestedExtraKeys.Add(requested.TalentId))
                    throw new InvalidOperationException($"额外技能/天赋 {requested.TalentId} 被重复选择。");
                extraRekeys[requested.SlotId] = requested.TalentId;
            }
        }

        var oldExtraKeys = new HashSet<int>(extraRekeys.Keys);
        foreach (var pair in extraRekeys)
            if (save.talentDic.ContainsKey(pair.Value) && !oldExtraKeys.Contains(pair.Value))
                throw new InvalidOperationException($"不能把额外技能/天赋改为 {pair.Value}：该存档位置已经被占用。");

        var targetBlessingLevel = edit.BlessingLevel;
        save.level = edit.Level;
        save.exp = 0;
        save.name = edit.Name.Trim();
        save.mainAttrDic[EAttrType.STR] = Math.Max(0, edit.Strength);
        save.mainAttrDic[EAttrType.DEX] = Math.Max(0, edit.Dexterity);
        save.mainAttrDic[EAttrType.INT] = Math.Max(0, edit.Intelligence);
        foreach (var growth in edit.GrowthAttributes)
            save.baseAttrUpDic[(EAttrType)growth.Type] = growth.Value;

        // 额外项目以天赋 ID 作为字典键。先保存对象并统一移除旧键，才能安全支持互换候选。
        var extraTargets = new Dictionary<int, SaveTalentData>();
        foreach (var pair in extraRekeys)
        {
            extraTargets[pair.Key] = save.talentDic[pair.Key];
            save.talentDic.Remove(pair.Key);
        }
        foreach (var requested in edit.TalentSlots)
        {
            var isExtra = extraTargets.TryGetValue(requested.SlotId, out var extraTarget);
            var target = isExtra ? extraTarget! : save.talentDic[requested.SlotId];
            target.id = requested.TalentId;
            var slotRule = bySlot[requested.SlotId];
            // 旧存档的固定主动槽即使含有其他职业技能也不占异化名额；只有原生额外槽保留来源标记。
            target.isInspired = slotRule.IsInspired;
            target.isAlien = slotRule.IsAlien;
            target.SetLevel(requested.Level);
            if (isExtra)
                save.talentDic[requested.TalentId] = target;
        }

        // 重新初始化运行时角色，使属性派生值、装备效果和技能对象与存档字段保持一致。
        hero.Init();

        // 新版本已移除 ClearAllBlessLevel，也没有提供可反向扣除随机赐福属性的原生方法。
        // 降级时保留界面中明确提交的三项主属性，只更新赐福等级并重建运行时数据。
        if (targetBlessingLevel < save.blessLevel)
        {
            save.blessLevel = targetBlessingLevel;
            hero.Init();
        }
        while (save.blessLevel < targetBlessingLevel)
        {
            var previousLevel = save.blessLevel;
            hero.BlessLevelUp();
            if (save.blessLevel <= previousLevel)
                throw new InvalidOperationException($"游戏无法把赐福等级提升到 {targetBlessingLevel}。");
        }
        // 游戏更新后由该方法根据赐福里程碑重算赐福天赋点。
        hero.heroTalentData.RecalcBlessTalentPointByMilestones();
        save.talentRemainPoint = Math.Max(0, edit.RemainingSkillPoints);
        hero.SetName(save.name);
        Game.eventMgr?.sendEvent(EEvent.talentChange, hero);
        Game.eventMgr?.sendEvent(EEvent.heroLevelUp, hero);
        SaveNow();
        return $"已保存角色“{GetHeroName(hero)}”，等级 {save.level}。";
    }

    internal static EditorResponse ChangeHeroQuality(int uniqueId, int targetQuality)
    {
        var lord = GetLord();
        var hero = FindHero(lord, uniqueId);
        if (hero.IsAdventureBusy())
            throw new InvalidOperationException("该角色正在进行冒险，请返回城镇后再修改品级。");
        var qualityTable = THeroQuality.create();
        if (!qualityTable.ContainsKey(targetQuality))
            throw new InvalidOperationException($"角色品级 {targetQuality} 不存在于当前游戏 THeroQuality 表中。");

        var previousQuality = hero.saveHeroData.quality;
        const int maximumSteps = 100;
        var steps = 0;
        while (hero.saveHeroData.quality != targetQuality)
        {
            if (++steps > maximumSteps)
                throw new InvalidOperationException("游戏原生品级修改没有到达目标品级，操作已中止。");
            var currentQuality = hero.saveHeroData.quality;
            var direction = currentQuality < targetQuality ? 1 : -1;
            var nextQuality = currentQuality + direction;
            if (!qualityTable.ContainsKey(nextQuality))
                throw new InvalidOperationException($"当前游戏品级表在 {currentQuality} 与目标品级 {targetQuality} 之间不连续。");

            // ChangeQuality 会原生重建主属性、基础属性和每级成长，并同步异化技能与技能点。
            // 100% 使用原生最高升品概率，0% 在品级大于 1 时固定降一级；循环会校验实际结果直至目标。
            hero.ChangeQuality(direction > 0 ? 100f : 0f);
            var changedQuality = hero.saveHeroData.quality;
            if (Math.Abs(changedQuality - currentQuality) != 1 || !qualityTable.ContainsKey(changedQuality))
                throw new InvalidOperationException($"游戏拒绝从品级 {currentQuality} 执行有效的逐级调整。");
        }

        SaveNow();
        var qualityName = qualityTable[targetQuality]?.name ?? $"品级 {targetQuality}";
        return new EditorResponse
        {
            Success = true,
            Message = previousQuality == targetQuality
                ? $"“{GetHeroName(hero)}”已经是“{qualityName}”，未修改属性。"
                : $"已使用游戏原生方法把“{GetHeroName(hero)}”从品级 {previousQuality} 调整为“{qualityName}”，并重算属性、成长与技能点。",
            Snapshot = GetSnapshot()
        };
    }

    private static int GetMaximumInspiredTalents()
    {
        var house = Game.dataMgr?.nowSeasonData?.townData?.GetHouse((EHouseType)101);
        return house?.houseAttrData == null
            ? 0
            : Math.Max(0, (int)Math.Round(house.houseAttrData.GetAttrValue((EHouseAttrType)10140, null)));
    }

    private static HeroEdit CreateHeroEdit(HeroData hero, int maximumLevel)
    {
        var save = hero.saveHeroData;
        var result = new HeroEdit
        {
            UniqueId = save.uniqueId,
            Name = GetHeroName(hero),
            Level = save.level,
            MaximumLevel = Math.Max(1, maximumLevel),
            BlessingLevel = save.blessLevel,
            Quality = save.quality,
            Strength = ReadAttribute(save, EAttrType.STR),
            Dexterity = ReadAttribute(save, EAttrType.DEX),
            Intelligence = ReadAttribute(save, EAttrType.INT),
            RemainingSkillPoints = save.talentRemainPoint,
            MaximumAlienSkills = Math.Max(0, save.GetNeededAlienSkillCount()),
            MaximumInspiredTalents = GetMaximumInspiredTalents(),
            TalentSlots = BuildTalentSlots(hero)
        };
        result.GrowthAttributes = CreateGrowthAttributeRules(hero);
        foreach (var pair in save.talentDic)
        {
            if (pair.Value?.isAlien == true) result.AlienSkillCount++;
            if (pair.Value?.isInspired == true) result.InspiredTalentCount++;
        }
        return result;
    }

    private static List<GrowthAttributeEdit> CreateGrowthAttributeRules(HeroData hero)
    {
        var result = new List<GrowthAttributeEdit>();
        var save = hero.saveHeroData;
        var scope = hero.tHeroJobData?.baseScopeArr;
        var total = hero.tHeroQualityData?.baseAttrGrow ?? 0;
        if (scope == null)
            return result;
        var orderedTypes = new[] { EAttrType.STR, EAttrType.DEX, EAttrType.INT };
        for (var row = 0; row < orderedTypes.Length; row++)
        {
            // 直接调用游戏新增的“可达整数范围”规则；它同时考虑单项比例和三项总和约束。
            DataTool.GetConstrainedIntRangeInScopeArrPartition(scope, total, row, out var minimum, out var maximum);
            var attrType = orderedTypes[row];
            result.Add(new GrowthAttributeEdit
            {
                Type = (int)attrType,
                Name = GetAttributeName(attrType),
                Value = save.baseAttrUpDic.ContainsKey(attrType) ? save.baseAttrUpDic[attrType] : 0,
                MinimumValue = minimum,
                MaximumValue = maximum
            });
        }
        result.Sort((a, b) => a.Type.CompareTo(b.Type));
        return result;
    }

    private static List<TalentSlotEdit> BuildTalentSlots(HeroData hero)
    {
        var result = new List<TalentSlotEdit>();
        var save = hero.saveHeroData;
        var runtime = hero.heroTalentData.talentDic;
        var talentTable = TTalent.create();
        var jobTable = THeroJob.create();
        // 同一角色中候选天赋的等级上限与候选本身有关，不随普通技能槽位变化。
        var candidateCapCache = new Dictionary<int, int>();
        var otherJobSkillPool = save.GetOtherJobSkillPool();
        var otherJobMasteryPool = hero.heroTalentData.GetOtherJobMasteryPool();
        var skillPositions = new HashSet<int>();
        var masteryPositions = new HashSet<int>();
        var skillPositionList = save.GetSkillPosList();
        var masteryPositionList = save.GetMasteryPosList();
        for (var index = 0; skillPositionList != null && index < skillPositionList.Count; index++)
            skillPositions.Add(skillPositionList[index]);
        for (var index = 0; masteryPositionList != null && index < masteryPositionList.Count; index++)
            masteryPositions.Add(masteryPositionList[index]);

        var basicSkillIds = new HashSet<int>();
        foreach (var pair in save.talentDic)
        {
            var saved = pair.Value;
            if (saved == null || saved.isAlien || saved.isInspired ||
                skillPositions.Contains(saved.posId) || !talentTable.ContainsKey(saved.id))
                continue;
            var skillId = talentTable[saved.id].skillId;
            if (skillId > 0)
                basicSkillIds.Add(skillId);
        }

        foreach (var pair in save.talentDic)
        {
            var saved = pair.Value;
            if (saved == null || !talentTable.ContainsKey(saved.id))
                continue;
            var currentTable = talentTable[saved.id];
            var currentRuntime = runtime.ContainsKey(pair.Key) ? runtime[pair.Key] : null;
            var cap = currentRuntime?.GetTalentLevelCap() ?? Math.Max(0, saved.level);
            var minimum = currentRuntime == null ? 0 : Math.Max(0, hero.heroTalentData.GetTalentMinSaveLevel(currentRuntime));
            var isExtra = saved.isAlien || saved.isInspired;
            var isTalentSkill = !isExtra && skillPositions.Contains(saved.posId);
            var isTalentMastery = !isExtra && masteryPositions.Contains(saved.posId);
            // CreateBaseSkillTalentDic 与 GetSkillPosList 是两条独立原生路径；不属于天赋技能位置的
            // 固定职业技能就是三个基础技能，不能只用单个 baseSkillId 判断。
            var isBaseSkill = !isExtra && currentTable.skillId > 0 && !isTalentSkill;
            var kind = saved.isInspired ? "启迪天赋" : saved.isAlien ? "异化技能" :
                isBaseSkill ? "基础技能" : isTalentSkill ? "天赋技能" : "天赋专精";
            var categoryOrder = isBaseSkill ? 0 : isTalentSkill ? 1 : isTalentMastery ? 2 :
                saved.isAlien ? 3 : saved.isInspired ? 4 : 2;
            var position = TableData.getTTalentPosData(saved.posId);
            var floor = currentRuntime?.tTalentFloorData ?? TableData.getTTalentFloorData(currentTable.floor);
            var slot = new TalentSlotEdit
            {
                TreeRow = position?.row ?? currentTable.floor,
                TreeColumn = position?.col ?? currentTable.index,
                RequiredHeroLevel = floor?.heroLevel ?? 1,
                IsLocked = currentRuntime?.IsLock() ?? false,
                SlotId = pair.Key,
                TalentId = saved.id,
                SkillId = currentTable.skillId,
                Kind = kind,
                Category = kind,
                CategoryOrder = categoryOrder,
                IsAlien = saved.isAlien,
                IsInspired = saved.isInspired,
                CanChangeTalent = saved.isAlien || saved.isInspired || isTalentSkill,
                Name = GetTalentDisplayName(currentTable),
                Level = saved.level,
                MinimumLevel = minimum,
                MaximumLevel = Math.Max(minimum, cap)
            };

            // 额外技能/天赋以天赋 ID 作为存档字典键；候选来自各自的游戏原生跨职业池，
            // 提交切换时会同步重建字典键并保留异化、启迪来源标记。
            if (saved.isAlien)
            {
                // 异化技能只能从游戏原生的其他职业技能池选择，并保持当前额外槽位的行与类型。
                for (var i = 0; otherJobSkillPool != null && i < otherJobSkillPool.Count; i++)
                {
                    var candidate = otherJobSkillPool[i];
                    if (candidate == null || candidate.skillId <= 0 ||
                        candidate.type != currentTable.type || candidate.floor != currentTable.floor)
                        continue;
                    slot.SkillOptions.Add(new SkillOption
                    {
                        TalentId = candidate.id,
                        SkillId = candidate.skillId,
                        Name = GetTalentDisplayName(candidate),
                        JobName = GetHeroJobName(jobTable, candidate.jobId),
                        MaximumLevel = GetCandidateTalentCap(hero, saved, candidate.id, cap, candidateCapCache)
                    });
                }
            }
            else if (saved.isInspired)
            {
                // 启迪候选完全来自游戏的其他职业专精池；当前项会在下方补回，便于保持不变。
                for (var i = 0; otherJobMasteryPool != null && i < otherJobMasteryPool.Count; i++)
                {
                    var candidate = otherJobMasteryPool[i];
                    if (candidate == null || candidate.masteryId <= 0)
                        continue;
                    slot.SkillOptions.Add(new SkillOption
                    {
                        TalentId = candidate.id,
                        SkillId = candidate.skillId,
                        Name = GetTalentDisplayName(candidate),
                        JobName = GetHeroJobName(jobTable, candidate.jobId),
                        MaximumLevel = GetCandidateTalentCap(hero, saved, candidate.id, cap, candidateCapCache)
                    });
                }
            }
            else if (isTalentSkill)
            {
                // 天赋技能按角色职业筛选，不按原槽位的 index 限制本职业候选。
                foreach (var candidatePair in talentTable)
                {
                    var candidate = candidatePair.Value;
                    if (candidate == null || candidate.jobId != save.jobId || candidate.skillId <= 0 ||
                        candidate.type != 1 || basicSkillIds.Contains(candidate.skillId))
                        continue;
                    slot.SkillOptions.Add(new SkillOption
                    {
                        TalentId = candidate.id,
                        SkillId = candidate.skillId,
                        Name = GetTalentDisplayName(candidate),
                        JobName = GetHeroJobName(jobTable, candidate.jobId),
                        MaximumLevel = GetCandidateTalentCap(hero, saved, candidate.id, cap, candidateCapCache)
                    });
                }
            }
            // 非候选的存档技能仍需保留，避免提交其他角色属性时丢失。
            if (!ContainsTalent(slot.SkillOptions, currentTable.id))
            {
                slot.SkillOptions.Add(new SkillOption
                {
                    TalentId = currentTable.id,
                    SkillId = currentTable.skillId,
                    Name = GetTalentDisplayName(currentTable),
                    JobName = GetHeroJobName(jobTable, currentTable.jobId),
                    MaximumLevel = Math.Max(minimum, cap),
                    IsCurrentOnly = isTalentSkill
                });
            }
            slot.SkillOptions.Sort((a, b) =>
            {
                var jobCompare = string.Compare(a.JobName, b.JobName, StringComparison.CurrentCulture);
                return jobCompare != 0 ? jobCompare : a.TalentId.CompareTo(b.TalentId);
            });
            result.Add(slot);
        }
        result.Sort((a, b) =>
        {
            var categoryCompare = a.CategoryOrder.CompareTo(b.CategoryOrder);
            return categoryCompare != 0 ? categoryCompare : a.SlotId.CompareTo(b.SlotId);
        });
        return result;
    }

    private static int GetCandidateTalentCap(
        HeroData hero,
        SaveTalentData current,
        int candidateId,
        int fallback,
        Dictionary<int, int> cache)
    {
        if (cache.TryGetValue(candidateId, out var cached))
            return cached;
        try
        {
            // 临时 TalentData 不写入存档，仅用于调用游戏的动态等级上限计算。
            var previewSave = SaveTalentData.Create(candidateId, 0, current.posId, current.isFixed);
            var preview = TalentData.Create(previewSave, hero);
            var result = Math.Max(0, preview.GetTalentLevelCap());
            cache[candidateId] = result;
            return result;
        }
        catch
        {
            return Math.Max(0, fallback);
        }
    }

    private static int GetMaximumHeroLevel(
        Il2CppSystem.Collections.Generic.Dictionary<int, THeroLevel>? levelTable = null)
    {
        levelTable ??= THeroLevel.create();
        var maximum = 0;
        foreach (var pair in levelTable)
            maximum = Math.Max(maximum, pair.Key);
        if (maximum < 1)
            throw new InvalidOperationException("当前游戏的角色等级表为空。");
        return maximum;
    }

    private static TEquip RequireEquipmentRequest(EquipmentEdit edit)
    {
        // 所有基础 ID 先通过当前游戏表验证，再调用原生 API，避免无效 ID 触发 IL2CPP 异常。
        var templates = TEquip.create();
        if (!templates.ContainsKey(edit.TemplateId))
            throw new InvalidOperationException($"装备模板 {edit.TemplateId} 不存在于当前游戏表中。");
        var template = templates[edit.TemplateId];
        var qualityTable = TEquipQuality.create();
        if (!qualityTable.ContainsKey(edit.Quality))
            throw new InvalidOperationException($"品级 {edit.Quality} 不存在于当前游戏表中。");
        var qualityOptions = new List<RuleOption>();
        foreach (var pair in qualityTable)
            qualityOptions.Add(new RuleOption { Value = pair.Key, Name = pair.Value.name });
        if (!GetAllowedQualities(template, qualityOptions).Contains(edit.Quality))
            throw new InvalidOperationException($"“{template.name}”不支持品级“{qualityTable[edit.Quality].name}”。");
        if (!TEquipLevel.create().ContainsKey(edit.Level))
            throw new InvalidOperationException($"装备等级 {edit.Level} 不存在于当前游戏规则表中。");
        if (edit.Level > EquipmentCraftLevelCap)
            throw new InvalidOperationException($"装备等级 {edit.Level} 超过制作上限 {EquipmentCraftLevelCap}。");
        return template;
    }

    private static List<int> GetAllowedQualities(
        TEquip template,
        List<RuleOption> qualities)
    {
        var result = new List<int>();
        foreach (var quality in qualities)
        {
            // 精良、稀有和魔法是实例品质，共用普通模板；掉落池的精确 baseQuality 筛选不适合作为制作资格。
            var templateQuality = (EItemQualityType)quality.Value switch
            {
                EItemQualityType.fine or EItemQualityType.rare or EItemQualityType.magic => (int)EItemQualityType.common,
                _ => quality.Value
            };
            if (templateQuality == template.baseQuality)
                result.Add(quality.Value);
        }
        result.Sort();
        return result;
    }

    private static List<int> GetAllowedSocketCounts(int level)
    {
        // 手动打造上限与掉落权重分离；未指定孔数时仍保留原生生成结果。
        var maximum = level >= TConstant.equipSlotLevel ? EquipmentManualSocketCap : 0;
        var counts = new List<int>();
        for (var count = 0; count <= maximum; count++)
            counts.Add(count);
        return counts;
    }

    private static void ValidateSocketTypes(EquipmentEdit edit, EquipmentRules rules)
    {
        if (!rules.CanAddSockets)
        {
            // 等级不足时原生随机也可能带出孔位，直接拒绝任何开孔请求。
            if (edit.SocketCount is > 0 || edit.SocketTypes?.Count > 0)
                throw new InvalidOperationException($"装备等级 {edit.Level} 低于开孔等级 {rules.SocketLevelRequirement}，不能添加符文孔。");
            return;
        }
        if (edit.SocketTypes == null)
            return;
        if (!edit.SocketCount.HasValue || edit.SocketTypes.Count != edit.SocketCount.Value)
            throw new InvalidOperationException("请先指定符文孔数量，并为每个孔提供一个样式或原生随机选项。");
        for (var index = 0; index < edit.SocketTypes.Count; index++)
            if (edit.SocketTypes[index] is int type && !rules.AllowedSocketTypes.Exists(option => option.Value == type))
                throw new InvalidOperationException($"第 {index + 1} 个符文孔的样式 {type} 不受当前游戏支持。");
    }

    private static void SetEquipmentSocketCount(SaveItemData save, TEquip template, int count, List<int?>? types)
    {
        var slotQuality = TEquipLevel.create()[save.level].inlayRuneQuality;
        save.slotRuneList.Clear();
        for (var index = 0; index < count; index++)
        {
            ERuneSlotType type;
            if (types?[index] is int selectedType)
                type = (ERuneSlotType)selectedType;
            else
            {
                // 与原生 EquipRandomSlot 一致：武器末孔、护具首孔可能随机使用另一种孔型。
                var attack = template.part <= 3;
                if (count > 1 && index == (attack ? count - 1 : 0) && UnityEngine.Random.Range(0, 2) == 1)
                    attack = !attack;
                type = attack ? ERuneSlotType.atk : ERuneSlotType.def;
            }
            var slot = SaveSlotRuneData.Create(index, type, slotQuality)
                ?? throw new InvalidOperationException($"游戏拒绝创建第 {index + 1} 个符文孔。");
            save.slotRuneList.Add(slot);
        }
        save.slotCount = count;
    }

    private static HeroData FindHero(LordData lord, int uniqueId)
    {
        for (var i = 0; i < lord.heroFieldList.Count; i++)
        {
            var hero = lord.heroFieldList[i]?.heroData;
            if (hero?.saveHeroData?.uniqueId == uniqueId)
                return hero;
        }
        throw new InvalidOperationException($"角色 {uniqueId} 已不存在，请刷新游戏数据。");
    }

    private static bool ContainsTalent(List<SkillOption> options, int talentId)
    {
        foreach (var option in options) if (option.TalentId == talentId) return true;
        return false;
    }

    private static Dictionary<(int Id, int Quality), SAffixInfo> BuildAffixPoolMap(
        TEquip template,
        int equipmentLevel,
        IEnumerable<int> affixQualities)
    {
        var result = new Dictionary<(int Id, int Quality), SAffixInfo>();
        foreach (var affixQuality in affixQualities)
        {
            var pool = EquipSys.GetEquipAffixPool(template.id, template.part, affixQuality, equipmentLevel);
            for (var i = 0; pool != null && i < pool.Count; i++)
                result[(pool[i].id, affixQuality)] = pool[i];
        }
        return result;
    }

    private static TEquip ResolveGeneratedEquipmentTemplate(SaveItemData saveItem, TEquip fallback)
    {
        var equipmentTable = TEquip.create();
        if (saveItem.quality == (int)EItemQualityType.myth && fallback.upMyth > 0 &&
            equipmentTable.ContainsKey(fallback.upMyth))
            return equipmentTable[fallback.upMyth];
        return saveItem.id > 0 && equipmentTable.ContainsKey(saveItem.id)
            ? equipmentTable[saveItem.id]
            : fallback;
    }

    private static Dictionary<(int Id, int Quality), float> BuildEquipmentSpecialAffixMap(
        TEquip template,
        int equipmentQuality)
    {
        var result = new Dictionary<(int Id, int Quality), float>();
        if (equipmentQuality != (int)EItemQualityType.legend &&
            equipmentQuality != (int)EItemQualityType.myth)
            return result;

        var rawAffixArr = template.legendAffixArr;
        if (rawAffixArr == null)
            return result;
        // IL2CPP 对二维数组只暴露通用对象，需要转换为游戏侧 Array 后按坐标读取。
        var affixArr = rawAffixArr.Cast<Il2CppSystem.Array>();

        // 每行第 1 列是词条 ID，第 2 列是百分制倍率；这与游戏追加专属词条的原生路径一致。
        for (var index = 0; index < affixArr.GetLength(0); index++)
        {
            var affixId = affixArr.GetValue(index, 0).Unbox<int>();
            if (affixId > 0)
                result[(affixId, equipmentQuality)] = affixArr.GetValue(index, 1).Unbox<int>() / 100f;
        }
        return result;
    }

    private static void EnsureUniqueGeneratedAffixes(
        EquipmentRules rules,
        Dictionary<(int Id, int Quality), SAffixInfo> poolByKey,
        Dictionary<(int Id, int Quality), float> equipmentSpecialAffixes)
    {
        bool IsFixed(AffixEdit affix) =>
            equipmentSpecialAffixes.ContainsKey((affix.Id, affix.Quality)) ||
            !poolByKey.ContainsKey((affix.Id, affix.Quality));

        var fixedIds = new HashSet<int>();
        foreach (var affix in rules.GeneratedAffixes)
            if (IsFixed(affix) && !fixedIds.Add(affix.Id))
                throw new InvalidOperationException($"固定词条 {affix.Id} 重复，无法生成无重复词条的装备预览。");

        var ownerById = new Dictionary<int, int>();
        var selectedBySlot = new Dictionary<int, AffixOption>();
        bool TryCandidate(AffixOption option, int slot, HashSet<int> visited)
        {
            if (!visited.Add(option.Id))
                return false;
            // 档位共享 ID 时，允许已占位的随机词条让出 ID，避免窄候选池被提前耗尽。
            if (ownerById.TryGetValue(option.Id, out var owner) && !TryAssign(owner, visited))
                return false;
            ownerById[option.Id] = slot;
            selectedBySlot[slot] = option;
            return true;
        }

        bool TryAssign(int slot, HashSet<int> visited)
        {
            var affix = rules.GeneratedAffixes[slot];
            var candidates = rules.AllowedAffixes.FindAll(option =>
                option.Quality == affix.Quality && !fixedIds.Contains(option.Id) &&
                poolByKey.ContainsKey((option.Id, option.Quality)));
            var original = candidates.Find(option => option.Id == affix.Id);
            if (original != null && TryCandidate(original, slot, visited))
                return true;
            var random = new WeightRandom<int>();
            var remaining = new Dictionary<int, AffixOption>();
            foreach (var option in candidates)
            {
                var weight = poolByKey[(option.Id, option.Quality)].weight;
                if (!visited.Contains(option.Id) && weight > 0)
                {
                    remaining.Add(option.Id, option);
                    random.AddEntry(option.Id, weight);
                }
            }
            while (remaining.Count > 0)
            {
                var selectedId = random.GetRandom();
                if (!remaining.TryGetValue(selectedId, out var selected))
                    throw new InvalidOperationException("游戏原生随机返回了不在当前词条池中的 ID。");
                remaining.Remove(selectedId);
                random.removeEntry(selectedId);
                if (TryCandidate(selected, slot, visited))
                    return true;
            }
            return false;
        }

        for (var slot = 0; slot < rules.GeneratedAffixes.Count; slot++)
        {
            var affix = rules.GeneratedAffixes[slot];
            if (!IsFixed(affix) && !TryAssign(slot, new HashSet<int>()))
                throw new InvalidOperationException($"“{affix.QualityName}”没有足够的不重复词条，无法替换重复词条 {affix.Id}，请重新选择装备。");
        }
        foreach (var pair in selectedBySlot)
        {
            var affix = rules.GeneratedAffixes[pair.Key];
            if (affix.Id == pair.Value.Id)
                continue;
            rules.GeneratedAffixes[pair.Key] = new AffixEdit
            {
                Id = pair.Value.Id,
                Quality = pair.Value.Quality,
                QualityName = pair.Value.QualityName,
                Name = pair.Value.Name,
                Level = affix.Level,
                Value = null
            };
        }
    }

    private static List<AffixValueRange> BuildAffixValueRanges(
        TAffix affix,
        int quality,
        float rate,
        int maximumLevel)
    {
        var result = new List<AffixValueRange>();
        // specialRandom 使用独立随机算法，当前游戏没有暴露端点；不能伪造范围并限制输入。
        if (affix.specialType == 1 || rate <= 0)
            return result;
        var qualityTable = TAffixQuality.create();
        if (!qualityTable.ContainsKey(quality))
            return result;
        var qualityRule = qualityTable[quality];
        if (qualityRule == null || qualityRule.valueRate <= 0)
            return result;

        for (var level = 1; level <= maximumLevel; level++)
        {
            try
            {
                // 由原生端点算法保留当前版本的倍率、取整和符号规则。
                var minimumData = SaveAffixData.Create(affix.id, quality, level, rate, EAffixValueType.min);
                var maximumData = SaveAffixData.Create(affix.id, quality, level, rate, EAffixValueType.max);
                if (minimumData == null || maximumData == null)
                    return new List<AffixValueRange>();
                result.Add(new AffixValueRange
                {
                    Level = level,
                    Minimum = Math.Min(minimumData.value, maximumData.value),
                    Maximum = Math.Max(minimumData.value, maximumData.value)
                });
            }
            catch
            {
                // 某些特殊词条不支持普通 min 创建路径，整组范围留空并交给游戏随机。
                return new List<AffixValueRange>();
            }
        }
        return result;
    }

    private static void AddAffixQualityLimit(
        EquipmentRules rules,
        Il2CppSystem.Collections.Generic.Dictionary<int, TAffixQuality> qualityTable,
        int quality,
        int count)
    {
        if (count <= 0)
            return;
        rules.AffixQualityLimits[quality] = count;
        rules.AffixQualityNames[quality] = qualityTable.ContainsKey(quality)
            ? qualityTable[quality].name
            : $"词条档位 {quality}";
    }

    private static string GetTalentDisplayName(TTalent talent)
    {
        if (talent.skillId > 0)
        {
            var skills = TSkill.create();
            if (skills.ContainsKey(talent.skillId))
                return $"{skills[talent.skillId].name}（技能 {talent.skillId}）";
        }
        if (talent.masteryId > 0)
        {
            // 天赋专精的实际效果由 masteryId 指向。TTalent.name 是天赋节点名称，个别成对节点
            // （例如“无畏”和“不屈”）与实际专精名称顺序不同，不能拿它标注启迪候选。
            var mastery = TableData.getTMasteryData(talent.masteryId);
            if (mastery != null && !string.IsNullOrWhiteSpace(mastery.name))
                return mastery.name;
        }
        return string.IsNullOrWhiteSpace(talent.name) ? $"天赋 {talent.id}" : talent.name;
    }

    private static string GetHeroJobName(
        Il2CppSystem.Collections.Generic.Dictionary<int, THeroJob> jobTable,
        int jobId) => jobTable.ContainsKey(jobId) && jobTable[jobId] != null
            ? jobTable[jobId].name ?? $"职业 {jobId}"
            : $"职业 {jobId}";

    private static string GetAffixName(TAffix affix) =>
        string.IsNullOrWhiteSpace(affix.des) ? $"词条 {affix.id}" : affix.des;

    private static LordData GetLord() => Game.dataMgr?.nowSeasonData?.lordData
        ?? throw new InvalidOperationException("请先启动游戏并进入一个游戏存档。");

    private static string GetHeroName(HeroData hero)
    {
        var name = hero.saveHeroData?.name;
        if (string.IsNullOrWhiteSpace(name)) name = hero.saveHeroData?.GetL10nName();
        return string.IsNullOrWhiteSpace(name) ? $"角色 #{hero.saveHeroData?.uniqueId}" : name;
    }

    private static float ReadAttribute(SaveHeroData save, EAttrType type) =>
        save.mainAttrDic != null && save.mainAttrDic.ContainsKey(type) ? save.mainAttrDic[type] : 0;

    private static string GetAttributeName(EAttrType type) => type switch
    {
        EAttrType.STR => "力量",
        EAttrType.DEX => "敏捷",
        EAttrType.INT => "智力",
        _ => type.ToString()
    };

    private static void SaveNow() =>
        // 只在完整操作成功后调用原生保存，校验失败时不会产生半完成存档。
        (Game.dataMgr?.nowSeasonData?.nativeSeasonData
         ?? throw new InvalidOperationException("当前游戏存档不可用。"))
        .SaveData();
}
