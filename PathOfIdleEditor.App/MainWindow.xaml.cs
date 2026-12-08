using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace PathOfIdleEditor.App;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<AffixEdit> _affixes = new();
    private readonly ICollectionView _affixView;
    private EditorSnapshot? _snapshot;
    private EquipmentRules? _equipmentRules;
    private ICollectionView? _equipmentView;
    private ICollectionView? _inventoryTemplateView;
    private ICollectionView? _inventoryView;
    private readonly Dictionary<HeroEdit, Dictionary<int, List<SkillOption>>> _talentSkillOptionCatalogs = new();
    private bool _loadingControls;
    private int _rulesRequestVersion;

    public MainWindow()
    {
        InitializeComponent();
        _affixView = CollectionViewSource.GetDefaultView(_affixes);
        _affixView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(AffixEdit.QualityName)));
        AffixesGrid.ItemsSource = _affixView;
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await RunAsync(async () =>
        {
            // 快照包含游戏当前版本的装备表、等级表、品级规则和角色技能树规则。
            var response = await BridgeClient.SendAsync(new EditorRequest { Action = "snapshot" });
            EnsureSuccess(response);
            _snapshot = response.Snapshot ?? throw new InvalidDataException("桥接没有返回游戏数据。");
            _talentSkillOptionCatalogs.Clear();

            _loadingControls = true;
            foreach (var template in _snapshot.EquipmentTemplates)
                template.Presentation = ResolveIcon(_snapshot.Icons, template.IconKey);
            _equipmentView = CollectionViewSource.GetDefaultView(_snapshot.EquipmentTemplates);
            EquipmentTemplateCombo.ItemsSource = _equipmentView;
            QualityCombo.ItemsSource = _snapshot.EquipmentQualities;
            QualityCombo.SelectedIndex = _snapshot.EquipmentQualities.Count > 0 ? 0 : -1;
            EquipmentLevelCombo.ItemsSource = _snapshot.EquipmentLevels;
            BlessingLevelCombo.ItemsSource = _snapshot.BlessingLevels;
            HeroQualityCombo.ItemsSource = _snapshot.HeroQualities;
            HeroCombo.ItemsSource = _snapshot.Heroes;
            BindInventory(_snapshot.Inventory);
            BindLord(_snapshot.Lord);
            EquipmentLevelCombo.SelectedIndex = _snapshot.EquipmentLevels.Count > 0 ? 0 : -1;
            HeroCombo.SelectedIndex = _snapshot.Heroes.Count > 0 ? 0 : -1;
            RefreshEquipmentTemplates();
            _loadingControls = false;
            await LoadEquipmentRulesAsync();
            return $"已读取当前游戏：{_snapshot.EquipmentTemplates.Count} 个装备模板，{_snapshot.Inventory.BagItems.Count} 组背包物品，{_snapshot.Heroes.Count} 名角色。";
        });
    }

    private void BindInventory(InventorySnapshot inventory)
    {
        // 桥接返回的是全新快照；用稳定字段恢复选项，避免添加后跳回当前类型的第一项。
        var selectedTemplate = InventoryTemplateCombo.SelectedItem as InventoryTemplate;
        var selectedBagItem = InventoryGrid.SelectedItem as InventoryItemEdit;
        if (_snapshot != null)
            _snapshot.Inventory = inventory;
        foreach (var template in inventory.AvailableItems)
            template.Presentation = ResolveIcon(inventory.Icons, template.IconKey);
        foreach (var item in inventory.BagItems)
            item.Presentation = ResolveIcon(inventory.Icons, item.IconKey);
        foreach (var currency in inventory.Currencies)
            currency.Presentation = ResolveIcon(inventory.Icons, currency.IconKey);
        CurrencyItems.ItemsSource = inventory.Currencies;
        CurrencyHint.Visibility = inventory.Currencies.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _inventoryTemplateView = CollectionViewSource.GetDefaultView(inventory.AvailableItems);
        _inventoryView = CollectionViewSource.GetDefaultView(inventory.BagItems);
        InventoryTemplateCombo.ItemsSource = _inventoryTemplateView;
        InventoryGrid.ItemsSource = _inventoryView;
        RefreshInventoryFilters();

        if (selectedTemplate != null)
        {
            var restoredTemplate = inventory.AvailableItems.FirstOrDefault(item =>
                item.Type == selectedTemplate.Type && item.Id == selectedTemplate.Id &&
                item.Quality == selectedTemplate.Quality && item.Level == selectedTemplate.Level);
            if (restoredTemplate != null && _inventoryTemplateView.Contains(restoredTemplate))
                InventoryTemplateCombo.SelectedItem = restoredTemplate;
        }
        EnsureInventoryTemplateSelection();

        if (selectedBagItem != null)
        {
            var restoredBagItem = inventory.BagItems.FirstOrDefault(item =>
                item.Container == selectedBagItem.Container && item.Type == selectedBagItem.Type && item.FieldIndex == selectedBagItem.FieldIndex &&
                item.Id == selectedBagItem.Id && item.Quality == selectedBagItem.Quality && item.Level == selectedBagItem.Level);
            if (restoredBagItem != null && _inventoryView.Contains(restoredBagItem))
                InventoryGrid.SelectedItem = restoredBagItem;
        }
    }

    private void InventoryTemplateSearchText_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_inventoryTemplateView == null)
            return;
        RefreshInventoryFilters();
        EnsureInventoryTemplateSelection();
    }

    private void BindLord(LordEdit lord)
    {
        var selectedJobId = (LordJobsGrid.SelectedItem as LordJobEdit)?.JobId;
        if (_snapshot != null)
            _snapshot.Lord = lord;
        foreach (var job in lord.Jobs)
        {
            job.Presentation = ResolveIcon(lord.Icons, job.IconKey);
            job.Portrait = ResolveIcon(lord.Icons, job.PortraitKey);
        }
        LordLevelText.Text = lord.Level.ToString(CultureInfo.InvariantCulture);
        LordLevelRuleText.Text = $"合法等级读取自当前游戏 TLordLevel 表：1-{lord.MaximumLevel}。";
        LordJobsGrid.ItemsSource = lord.Jobs;
        LordJobsGrid.SelectedItem = lord.Jobs.FirstOrDefault(job => job.JobId == selectedJobId) ?? lord.Jobs.FirstOrDefault();
    }

    private void LordJobsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loadingControls && LordJobDetails.DataContext is LordJobEdit previous &&
            !ReferenceEquals(previous, LordJobsGrid.SelectedItem) && LordJobsGrid.Items.Contains(previous) &&
            HasValidationError(LordJobDetails))
        {
            LordJobsGrid.SelectedItem = previous;
            SetStatus("请先将当前职业的魔偶等级改为整数。", false);
            return;
        }
        if (LordJobsGrid.SelectedItem is not LordJobEdit job)
        {
            LordJobDetails.DataContext = null;
            LordTalentRuleText.Text = "请选择一个职业魔偶。";
            return;
        }
        if (ReferenceEquals(LordJobDetails.DataContext, job))
            return;
        SyncLordJobRule(job);
        LordJobDetails.DataContext = job;
        RefreshLordJobDetails(job);
    }

    private void SyncLordJobRule(LordJobEdit job)
    {
        var rule = _snapshot?.Lord.JobLevelRules.FirstOrDefault(item => item.Level == job.Level);
        if (rule == null)
            return;
        job.RequiredLordLevel = rule.RequiredLordLevel;
        job.TotalAttributePoints = rule.TotalAttributePoints;
        var attributeRule = job.AttributeRules.FirstOrDefault(item => item.Level == job.Level);
        if (attributeRule != null)
        {
            // 当前游戏的魔偶属性为固定成长，切换等级时同步原生累计值。
            job.TotalAttributePoints = attributeRule.TotalAttributePoints;
            job.StrengthMinimum = attributeRule.StrengthMinimum;
            job.StrengthMaximum = attributeRule.StrengthMaximum;
            job.DexterityMinimum = attributeRule.DexterityMinimum;
            job.DexterityMaximum = attributeRule.DexterityMaximum;
            job.IntelligenceMinimum = attributeRule.IntelligenceMinimum;
            job.IntelligenceMaximum = attributeRule.IntelligenceMaximum;
            if (job.StrengthMinimum == job.StrengthMaximum)
                job.Strength = job.StrengthMinimum;
            if (job.DexterityMinimum == job.DexterityMaximum)
                job.Dexterity = job.DexterityMinimum;
            if (job.IntelligenceMinimum == job.IntelligenceMaximum)
                job.Intelligence = job.IntelligenceMinimum;
        }
    }

    private async void ApplyLordButton_Click(object sender, RoutedEventArgs e)
    {
        await RunAsync(async () =>
        {
            if (HasValidationError(LordJobDetails))
                throw new InvalidOperationException("魔偶等级只能填写整数。");
            var lord = _snapshot?.Lord ?? throw new InvalidOperationException("请先连接并读取游戏数据。");
            var level = ParseInt(LordLevelText.Text, "崇拜者等级");
            if (level < 1 || level > lord.MaximumLevel)
                throw new InvalidOperationException($"当前游戏表允许的崇拜者等级为 1-{lord.MaximumLevel}。");
            lord.Level = level;
            // 桌面端不强制六个职业一起合法；桥接只对实际修改的魔偶按最新游戏规则校验。
            foreach (var job in lord.Jobs)
            {
                if (job.Level < 1 || job.Level > job.MaximumLevel)
                    throw new InvalidOperationException($"“{job.JobName}”魔偶等级合法范围为 1-{job.MaximumLevel}。");
                SyncLordJobRule(job);
            }
            var response = await BridgeClient.SendAsync(new EditorRequest
            {
                Action = "updateLord",
                Lord = new LordEdit { Level = lord.Level, Jobs = lord.Jobs }
            });
            EnsureSuccess(response);
            BindLord(response.Lord ?? throw new InvalidDataException("桥接没有返回更新后的崇拜者数据。"));
            return response.Message;
        });
    }

    private void InventorySearchText_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_inventoryView == null)
            return;
        RefreshInventoryFilters();
    }

    private void InventoryTypeTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // 子控件的 SelectionChanged 会冒泡到 TabControl，只处理类型 Tab 自己的切换事件。
        if (e.Source != InventoryTypeTabs || _inventoryTemplateView == null || _inventoryView == null)
            return;
        RefreshInventoryFilters();
        EnsureInventoryTemplateSelection();
        if (InventoryGrid.SelectedItem != null && !_inventoryView.Contains(InventoryGrid.SelectedItem))
            InventoryGrid.SelectedItem = null;
    }

    private void RefreshInventoryFilters()
    {
        if (_inventoryTemplateView == null || _inventoryView == null)
            return;
        var type = GetSelectedInventoryType();
        var templateKeyword = InventoryTemplateSearchText.Text.Trim();
        var bagKeyword = InventorySearchText.Text.Trim();
        _inventoryTemplateView.Filter = item => item is InventoryTemplate template && template.Type == type &&
            !(template.Type == 1 && template.Id is 1 or 2 or 3) &&
            (string.IsNullOrWhiteSpace(templateKeyword) ||
             template.Name.Contains(templateKeyword, StringComparison.CurrentCultureIgnoreCase) ||
             template.Id.ToString(CultureInfo.InvariantCulture).Contains(templateKeyword, StringComparison.OrdinalIgnoreCase) ||
             template.LevelDescription.Contains(templateKeyword, StringComparison.CurrentCultureIgnoreCase));
        _inventoryView.Filter = item => item is InventoryItemEdit inventoryItem && inventoryItem.Type == type &&
            !(inventoryItem.Type == 1 && inventoryItem.Id is 1 or 2 or 3) &&
            (string.IsNullOrWhiteSpace(bagKeyword) ||
             inventoryItem.Name.Contains(bagKeyword, StringComparison.CurrentCultureIgnoreCase) ||
             inventoryItem.Id.ToString(CultureInfo.InvariantCulture).Contains(bagKeyword, StringComparison.OrdinalIgnoreCase));
        _inventoryTemplateView.Refresh();
        _inventoryView.Refresh();
    }

    private void EnsureInventoryTemplateSelection()
    {
        if (_inventoryTemplateView == null)
            return;
        if (InventoryTemplateCombo.SelectedItem != null &&
            !_inventoryTemplateView.Contains(InventoryTemplateCombo.SelectedItem))
            InventoryTemplateCombo.SelectedItem = null;
        if (InventoryTemplateCombo.SelectedItem == null && !_inventoryTemplateView.IsEmpty)
            InventoryTemplateCombo.SelectedIndex = 0;
    }

    private int GetSelectedInventoryType()
    {
        if (InventoryTypeTabs.SelectedItem is TabItem tab &&
            int.TryParse(tab.Tag?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var type))
            return type;
        return 1;
    }

    private async void AddInventoryButton_Click(object sender, RoutedEventArgs e)
    {
        await RunAsync(async () =>
        {
            var template = InventoryTemplateCombo.SelectedItem as InventoryTemplate
                ?? throw new InvalidOperationException("请选择要增加的物品。");
            var count = ParseInt(AddInventoryCountText.Text, "增加数量");
            if (count <= 0)
                throw new InvalidOperationException("增加数量必须大于 0。");
            var response = await BridgeClient.SendAsync(new EditorRequest
            {
                Action = "addInventoryItem",
                InventoryAdd = new InventoryAddEdit
                {
                    Type = template.Type, Id = template.Id, Quality = template.Quality,
                    Level = template.Level, Count = count
                }
            });
            EnsureSuccess(response);
            BindInventory(response.Inventory ?? throw new InvalidDataException("桥接没有返回最新背包数据。"));
            return response.Message;
        });
    }

    private async void ApplyInventoryCountButton_Click(object sender, RoutedEventArgs e)
    {
        await RunAsync(async () =>
        {
            if (HasValidationError(InventoryItemEditor))
                throw new InvalidOperationException("物品数量只能填写大于等于 0 的整数。");
            var item = InventoryGrid.SelectedItem as InventoryItemEdit
                ?? throw new InvalidOperationException("请先选择要修改的背包物品。");
            if (item.Count < 0)
                throw new InvalidOperationException("物品数量不能小于 0；填 0 可以删除该堆叠。");
            var response = await BridgeClient.SendAsync(new EditorRequest
            {
                Action = "updateInventoryItem",
                InventoryItem = item
            });
            EnsureSuccess(response);
            BindInventory(response.Inventory ?? throw new InvalidDataException("桥接没有返回最新背包数据。"));
            return response.Message;
        });
    }

    private async void EquipmentSearchText_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_equipmentView == null || _loadingControls)
            return;
        RefreshEquipmentTemplates();
        await LoadEquipmentRulesAsync();
    }

    private async void EquipmentSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingControls)
            return;
        if (sender == QualityCombo || sender == EquipmentJobCombo || sender == EquipmentSetCombo)
            RefreshEquipmentTemplates();
        await LoadEquipmentRulesAsync();
    }

    private void RefreshEquipmentTemplates()
    {
        if (_equipmentView == null)
            return;
        var wasLoading = _loadingControls;
        _loadingControls = true;
        try
        {
            var keyword = EquipmentSearchText.Text.Trim();
            var quality = (QualityCombo.SelectedItem as RuleOption)?.Value;
            var qualityTemplates = _snapshot?.EquipmentTemplates
                .Where(item => quality.HasValue && item.AllowedQualities.Contains(quality.Value)).ToList()
                ?? new List<EquipmentTemplate>();
            var hasSets = qualityTemplates.Any(item => item.SetId > 0);
            EquipmentSetFilters.Visibility = hasSets ? Visibility.Visible : Visibility.Collapsed;
            var selectedJob = (EquipmentJobCombo.SelectedItem as RuleOption)?.Value ?? -1;
            var selectedSet = (EquipmentSetCombo.SelectedItem as RuleOption)?.Value ?? -1;
            var jobs = qualityTemplates.Where(item => item.SetId > 0)
                .GroupBy(item => item.JobId).OrderBy(group => group.Key)
                .Select(group => new RuleOption { Value = group.Key, Name = group.First().JobName })
                .Prepend(new RuleOption { Value = -1, Name = "全部职业" }).ToList();
            EquipmentJobCombo.ItemsSource = jobs;
            EquipmentJobCombo.SelectedItem = jobs.FirstOrDefault(item => item.Value == selectedJob) ?? jobs[0];
            selectedJob = ((RuleOption)EquipmentJobCombo.SelectedItem).Value;
            var sets = qualityTemplates.Where(item => item.SetId > 0 && (selectedJob == -1 || item.JobId == selectedJob))
                .GroupBy(item => item.SetId).OrderBy(group => group.Key)
                .Select(group => new RuleOption { Value = group.Key, Name = group.First().SetName })
                .Prepend(new RuleOption { Value = -1, Name = "全部套装类型" }).ToList();
            EquipmentSetCombo.ItemsSource = sets;
            EquipmentSetCombo.SelectedItem = sets.FirstOrDefault(item => item.Value == selectedSet) ?? sets[0];
            selectedSet = ((RuleOption)EquipmentSetCombo.SelectedItem).Value;
            _equipmentView.Filter = item => item is EquipmentTemplate equipment &&
                quality.HasValue && equipment.AllowedQualities.Contains(quality.Value) &&
                (!hasSets || ((selectedJob == -1 || equipment.JobId == selectedJob) &&
                              (selectedSet == -1 || equipment.SetId == selectedSet))) &&
                (string.IsNullOrWhiteSpace(keyword) ||
                 equipment.Name.Contains(keyword, StringComparison.CurrentCultureIgnoreCase) ||
                 equipment.Id.ToString(CultureInfo.InvariantCulture).Contains(keyword, StringComparison.OrdinalIgnoreCase));
            _equipmentView.Refresh();
            if (EquipmentTemplateCombo.SelectedItem != null && !_equipmentView.Contains(EquipmentTemplateCombo.SelectedItem))
                EquipmentTemplateCombo.SelectedItem = null;
            if (EquipmentTemplateCombo.SelectedItem == null && !_equipmentView.IsEmpty)
                EquipmentTemplateCombo.SelectedIndex = 0;
            if (_equipmentView.IsEmpty)
            {
                ++_rulesRequestVersion;
                ClearEquipmentRules("当前品质、分类及搜索条件没有可用装备。");
            }
        }
        finally
        {
            _loadingControls = wasLoading;
        }
    }

    private void ClearEquipmentRules(string message)
    {
        _equipmentRules = null;
        _affixes.Clear();
        AffixQualityCombo.ItemsSource = null;
        AllowedAffixCombo.ItemsSource = null;
        EquipmentForgeLevelCombo.ItemsSource = null;
        EquipmentSocketCombo.ItemsSource = null;
        EquipmentForgeLevelCombo.IsEnabled = false;
        EquipmentSocketCombo.IsEnabled = false;
        GenerateEquipmentButton.IsEnabled = false;
        SocketRuleText.Text = "";
        AffixRuleText.Text = message;
    }

    private async Task LoadEquipmentRulesAsync()
    {
        var requestVersion = ++_rulesRequestVersion;
        _equipmentRules = null;
        GenerateEquipmentButton.IsEnabled = false;
        EquipmentForgeLevelCombo.IsEnabled = false;
        EquipmentSocketCombo.IsEnabled = false;
        _affixes.Clear();
        AffixQualityCombo.ItemsSource = null;
        AllowedAffixCombo.ItemsSource = null;
        if (EquipmentTemplateCombo.SelectedItem is not EquipmentTemplate template ||
            QualityCombo.SelectedItem is not RuleOption quality ||
            EquipmentLevelCombo.SelectedItem is not int level)
        {
            ClearEquipmentRules("当前筛选没有可用装备，或尚未选择装备等级。");
            return;
        }

        // 连续切换下拉框时只接受最后一次响应，避免较慢的旧响应覆盖当前选择。
        AffixRuleText.Text = "正在读取当前游戏的词条池和数量限制……";
        SocketRuleText.Text = "正在读取符文孔规则……";
        try
        {
            var response = await BridgeClient.SendAsync(new EditorRequest
            {
                Action = "equipmentRules",
                Equipment = new EquipmentEdit { TemplateId = template.Id, Quality = quality.Value, Level = level }
            });
            if (requestVersion != _rulesRequestVersion)
                return;
            EnsureSuccess(response);
            _equipmentRules = response.EquipmentRules ?? throw new InvalidDataException("桥接没有返回装备规则。");
            var previousForgeLevel = EquipmentForgeLevelCombo.SelectedItem is int selectedForgeLevel
                ? selectedForgeLevel : 0;
            EquipmentForgeLevelCombo.ItemsSource = _equipmentRules.AllowedForgeLevels;
            EquipmentForgeLevelCombo.SelectedItem = _equipmentRules.AllowedForgeLevels.Contains(previousForgeLevel)
                ? previousForgeLevel
                : _equipmentRules.AllowedForgeLevels.FirstOrDefault();
            EquipmentForgeLevelCombo.IsEnabled = true;
            var previousSocketCount = (EquipmentSocketCombo.SelectedItem as RuleOption)?.Value ?? -1;
            var sockets = _equipmentRules.AllowedSocketCounts
                .Select(count => new RuleOption { Value = count, Name = $"{count}孔" })
                .Prepend(new RuleOption { Value = -1, Name = "随机" }).ToList();
            EquipmentSocketCombo.ItemsSource = sockets;
            EquipmentSocketCombo.SelectedItem = sockets.FirstOrDefault(item => item.Value == previousSocketCount) ?? sockets[0];
            EquipmentSocketCombo.IsEnabled = _equipmentRules.AllowedSocketCounts.Count > 0;
            SocketRuleText.Text = _equipmentRules.AllowedSocketCounts.Count == 0
                ? "桥接未提供符文孔规则，请更新桥接 DLL。当前仅保留原生随机。"
                : $"开孔等级 {_equipmentRules.SocketLevelRequirement}，可选 0-{_equipmentRules.AllowedSocketCounts.Max()} 孔；默认原生随机。";
            var affixCategories = _equipmentRules.AffixQualityLimits
                .OrderBy(pair => pair.Key)
                .Select(pair => new AffixCategoryOption
                {
                    Quality = pair.Key,
                    Name = _equipmentRules.AffixQualityNames.TryGetValue(pair.Key, out var name) ? name : $"词条档位 {pair.Key}",
                    Limit = pair.Value
                })
                .ToList();
            AffixQualityCombo.ItemsSource = affixCategories;
            AffixQualityCombo.SelectedIndex = affixCategories.Count > 0 ? 0 : -1;
            _affixes.Clear();
            foreach (var affix in _equipmentRules.GeneratedAffixes)
            {
                // 自动生成的初始词条也默认使用当前装备规则允许的最高等级。
                var editableAffix = CloneAffix(affix);
                editableAffix.Level = _equipmentRules.MaximumAffixLevel;
                _affixes.Add(editableAffix);
            }
            var qualityLimits = string.Join("，", _equipmentRules.AffixQualityLimits
                .OrderBy(pair => pair.Key)
                .Select(pair => $"{(_equipmentRules.AffixQualityNames.TryGetValue(pair.Key, out var name) ? name : $"档位 {pair.Key}")}最多 {pair.Value} 条"));
            var maximumForgeLevel = _equipmentRules.AllowedForgeLevels.Max();
            AffixRuleText.Text = $"游戏规则：锻造等级 0-{maximumForgeLevel}；总计最多 {_equipmentRules.MaximumAffixCount} 条；{qualityLimits}；词条等级 1-{_equipmentRules.MaximumAffixLevel}；合法候选 {_equipmentRules.AllowedAffixes.Count} 条；数值范围随词条等级联动但仅供参考，不限制输入，留空时由游戏随机。";
            GenerateEquipmentButton.IsEnabled = true;
            SetStatus("已根据当前装备、品级和等级刷新游戏规则。", true);
        }
        catch (Exception exception)
        {
            if (requestVersion != _rulesRequestVersion)
                return;
            ClearEquipmentRules($"无法读取规则：{exception.Message}");
            SetStatus($"读取装备规则失败：{exception.Message}", false);
        }
    }

    private void AffixQualityCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_equipmentRules == null || AffixQualityCombo.SelectedItem is not AffixCategoryOption category)
        {
            AllowedAffixCombo.ItemsSource = null;
            return;
        }

        // 每次只显示当前词条档位的原生候选池，避免不同档位的数量规则混在一起。
        var options = _equipmentRules.AllowedAffixes
            .Where(option => option.Quality == category.Quality)
            .OrderBy(option => option.Id)
            .ToList();
        AllowedAffixCombo.ItemsSource = options;
        AllowedAffixCombo.SelectedIndex = options.Count > 0 ? 0 : -1;
    }

    private void AddAffixButton_Click(object sender, RoutedEventArgs e)
    {
        if (_equipmentRules == null)
        {
            SetStatus("请先选择合法的装备、品级和等级。", false);
            return;
        }
        if (_affixes.Count >= _equipmentRules.MaximumAffixCount)
        {
            SetStatus($"当前品级最多允许 {_equipmentRules.MaximumAffixCount} 条词条。", false);
            return;
        }
        if (AllowedAffixCombo.SelectedItem is not AffixOption option)
        {
            SetStatus("当前组合没有可添加的合法词条。", false);
            return;
        }
        if (_affixes.Any(affix => affix.Id == option.Id))
        {
            SetStatus("同一个词条不能重复添加。", false);
            return;
        }
        var currentQualityCount = _affixes.Count(affix => affix.Quality == option.Quality);
        if (!_equipmentRules.AffixQualityLimits.TryGetValue(option.Quality, out var qualityLimit) ||
            currentQualityCount >= qualityLimit)
        {
            SetStatus($"{option.QualityName}最多允许 {qualityLimit} 条词条。", false);
            return;
        }
        var defaultLevel = _equipmentRules.MaximumAffixLevel;
        var defaultRange = option.ValueRanges.FirstOrDefault(range => range.Level == defaultLevel);
        _affixes.Add(new AffixEdit
        {
            Id = option.Id,
            Quality = option.Quality,
            QualityName = option.QualityName,
            Name = option.Name,
            // 新增词条默认填入游戏当前规则允许的最高等级，用户仍可在表格中下调。
            Level = defaultLevel,
            ValueRanges = option.ValueRanges.Select(range => new AffixValueRange
            {
                Level = range.Level, Minimum = range.Minimum, Maximum = range.Maximum
            }).ToList(),
            // 有原生范围时默认最大值；特殊随机等无范围词条保持空值并交给游戏生成。
            Value = defaultRange?.Maximum
        });
        SetStatus($"已添加词条 {option.Id}，提交前仍会由游戏规则复核。", true);
    }

    private void RemoveAffixButton_Click(object sender, RoutedEventArgs e)
    {
        if (AffixesGrid.SelectedItem is not AffixEdit affix)
        {
            SetStatus("请先在词条表格中选择要删除的一行。", false);
            return;
        }
        _affixes.Remove(affix);
        SetStatus($"已从待生成装备中删除词条 {affix.Id}。", true);
    }

    private async void GenerateEquipmentButton_Click(object sender, RoutedEventArgs e)
    {
        await RunAsync(async () =>
        {
            CommitGrid(AffixesGrid);
            if (HasValidationError(AffixesGrid))
                throw new InvalidOperationException("词条等级和数值只能填写整数；词条数值可以留空并由游戏随机生成。");
            var template = EquipmentTemplateCombo.SelectedItem as EquipmentTemplate
                ?? throw new InvalidOperationException("请选择装备模板。");
            var quality = QualityCombo.SelectedItem as RuleOption
                ?? throw new InvalidOperationException("该装备没有可用的合法品级。");
            var level = EquipmentLevelCombo.SelectedItem is int selectedLevel
                ? selectedLevel : throw new InvalidOperationException("请选择合法装备等级。");
            var forgeLevel = EquipmentForgeLevelCombo.SelectedItem is int selectedForgeLevel
                ? selectedForgeLevel : throw new InvalidOperationException("请选择合法锻造等级。");
            if (_equipmentRules == null)
                throw new InvalidOperationException("尚未读取当前组合的游戏规则。");
            var socketOption = EquipmentSocketCombo.SelectedItem as RuleOption
                ?? throw new InvalidOperationException("请选择符文孔数量或原生随机。");
            int? socketCount = socketOption.Value == -1 ? null : socketOption.Value;
            if (socketCount.HasValue && !_equipmentRules.AllowedSocketCounts.Contains(socketCount.Value))
                throw new InvalidOperationException("符文孔数量不适用于当前装备品质和等级。");
            // UI 先给出即时反馈；桥接层收到请求后仍会按最新游戏规则再次验证。
            foreach (var affix in _affixes)
            {
                if (affix.Level < 1 || affix.Level > _equipmentRules.MaximumAffixLevel)
                    throw new InvalidOperationException($"词条 {affix.Id} 的合法等级为 1-{_equipmentRules.MaximumAffixLevel}。");
            }
            var response = await BridgeClient.SendAsync(new EditorRequest
            {
                Action = "generateEquipment",
                Equipment = new EquipmentEdit
                {
                    TemplateId = template.Id,
                    Quality = quality.Value,
                    Level = level,
                    ForgeLevel = forgeLevel,
                    SocketCount = socketCount,
                    Affixes = _affixes.Select(CloneAffix).ToList()
                }
            });
            EnsureSuccess(response);
            return response.Message;
        });
    }

    private void HeroCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (HeroCombo.SelectedItem is not HeroEdit hero)
        {
            BindTalentTree(null);
            return;
        }
        HeroNameText.Text = hero.Name;
        HeroLevelText.Text = hero.Level.ToString(CultureInfo.InvariantCulture);
        StrengthText.Text = hero.Strength.ToString(CultureInfo.InvariantCulture);
        DexterityText.Text = hero.Dexterity.ToString(CultureInfo.InvariantCulture);
        IntelligenceText.Text = hero.Intelligence.ToString(CultureInfo.InvariantCulture);
        RemainingPointsText.Text = hero.RemainingSkillPoints.ToString(CultureInfo.InvariantCulture);
        BlessingLevelCombo.SelectedItem = hero.BlessingLevel;
        HeroQualityCombo.SelectedItem = _snapshot?.HeroQualities.FirstOrDefault(item => item.Value == hero.Quality);
        GrowthGrid.ItemsSource = hero.GrowthAttributes;
        PrepareTalentSkillOptions(hero);
        BindTalentTree(hero);
        var growthTotal = hero.GrowthAttributes.Sum(item => item.Value);
        GrowthRuleText.Text = $"可直接编辑且不消耗血肉结晶；单项范围与总成长读取自当前职业、品级的游戏规则。当前总和 {growthTotal:0.###}。";
        ExtraTalentRuleText.Text = $"异化技能 {hero.AlienSkillCount}/{hero.MaximumAlienSkills}，启迪天赋 {hero.InspiredTalentCount}/{hero.MaximumInspiredTalents}；现有项目可直接修改技能或天赋及其等级。";
        SetStatus($"已选择“{hero.Name}”；角色合法等级为 1-{hero.MaximumLevel}。", true);
    }

    private async void ChangeHeroQualityButton_Click(object sender, RoutedEventArgs e)
    {
        var hero = HeroCombo.SelectedItem as HeroEdit;
        var quality = HeroQualityCombo.SelectedItem as RuleOption;
        if (hero == null || quality == null)
        {
            SetStatus("操作失败：请选择角色和目标品级。", false);
            return;
        }
        hero.Quality = quality.Value;
        await RunHeroActionAsync("changeHeroQuality");
    }

    private async Task RunHeroActionAsync(string action)
    {
        await RunAsync(async () =>
        {
            var hero = HeroCombo.SelectedItem as HeroEdit
                ?? throw new InvalidOperationException("请选择角色。");
            var response = await BridgeClient.SendAsync(new EditorRequest { Action = action, Hero = hero });
            EnsureSuccess(response);
            var refreshed = response.Snapshot ?? throw new InvalidDataException("桥接没有返回更新后的角色数据。");
            _snapshot = refreshed;
            _talentSkillOptionCatalogs.Clear();
            BlessingLevelCombo.ItemsSource = refreshed.BlessingLevels;
            HeroQualityCombo.ItemsSource = refreshed.HeroQualities;
            HeroCombo.ItemsSource = refreshed.Heroes;
            HeroCombo.SelectedItem = refreshed.Heroes.FirstOrDefault(item => item.UniqueId == hero.UniqueId);
            BindInventory(refreshed.Inventory);
            return response.Message;
        });
    }

    private void PrepareTalentSkillOptions(HeroEdit hero)
    {
        foreach (var slot in hero.TalentSlots)
        foreach (var option in slot.SkillOptions)
        {
            option.Presentation = _snapshot?.TalentDefinitions.GetValueOrDefault(option.TalentId)
                ?? new TalentDefinition
                {
                    Description = "桥接未提供图鉴说明，请更新桥接 DLL 并重启游戏。",
                    IconWarning = "桥接未提供图标。"
                };
            option.Presentation.LoadIcon();
        }
        // 为每个角色保留完整候选池，切换角色后仍可恢复之前被占用技能隐藏的选项。
        if (!_talentSkillOptionCatalogs.ContainsKey(hero))
        {
            var catalogs = new Dictionary<int, List<SkillOption>>();
            foreach (var slot in hero.TalentSlots)
                if (slot.Category == "天赋技能")
                    catalogs[slot.SlotId] = slot.SkillOptions.ToList();
            _talentSkillOptionCatalogs.Add(hero, catalogs);
        }
        RefreshTalentSkillOptions(hero);
    }

    private void RefreshTalentSkillOptions(HeroEdit hero)
    {
        var catalogs = _talentSkillOptionCatalogs[hero];
        var selectedSkillIds = hero.TalentSlots
            .Where(item => item.Category == "天赋技能")
            .Select(item => item.SkillId)
            .ToHashSet();
        foreach (var slot in hero.TalentSlots)
        {
            if (slot.Category != "天赋技能" ||
                !catalogs.TryGetValue(slot.SlotId, out var catalog))
                continue;
            // 保留当前项，但不允许重新选择已替换的非候选技能或其他槽位占用的技能。
            slot.SkillOptions = catalog
                .Where(option => option.TalentId == slot.TalentId ||
                    (!option.IsCurrentOnly && !selectedSkillIds.Contains(option.SkillId)))
                .ToList();
        }
    }

    private async void ApplyHeroButton_Click(object sender, RoutedEventArgs e)
    {
        await RunAsync(async () =>
        {
            CommitGrid(GrowthGrid);
            if (HasValidationError(TalentDetails))
                throw new InvalidOperationException("技能等级只能填写整数。");
            var hero = HeroCombo.SelectedItem as HeroEdit
                ?? throw new InvalidOperationException("请选择角色。");
            var level = ParseInt(HeroLevelText.Text, "角色等级");
            if (level < 1 || level > hero.MaximumLevel)
                throw new InvalidOperationException($"当前游戏规则允许的角色等级为 1-{hero.MaximumLevel}。");
            foreach (var slot in hero.TalentSlots)
            {
                if (slot.Level < slot.MinimumLevel || slot.Level > slot.MaximumLevel)
                    throw new InvalidOperationException($"位置 {slot.SlotId}“{slot.Name}”的合法等级为 {slot.MinimumLevel}-{slot.MaximumLevel}。");
            }
            foreach (var growth in hero.GrowthAttributes)
            {
                if (Math.Abs(growth.Value - MathF.Round(growth.Value)) > 0.0001f)
                    throw new InvalidOperationException($"“{growth.Name}”每级成长必须是整数。");
                if (growth.Value < growth.MinimumValue || growth.Value > growth.MaximumValue)
                    throw new InvalidOperationException($"“{growth.Name}”每级成长合法范围为 {growth.MinimumValue}-{growth.MaximumValue}。");
            }
            hero.Name = HeroNameText.Text;
            hero.Level = level;
            hero.BlessingLevel = BlessingLevelCombo.SelectedItem is int blessingLevel
                ? blessingLevel
                : throw new InvalidOperationException("请选择合法赐福等级。");
            hero.Strength = ParseFloat(StrengthText.Text, "力量");
            hero.Dexterity = ParseFloat(DexterityText.Text, "敏捷");
            hero.Intelligence = ParseFloat(IntelligenceText.Text, "智力");
            hero.RemainingSkillPoints = ParseInt(RemainingPointsText.Text, "剩余技能点");
            var response = await BridgeClient.SendAsync(new EditorRequest { Action = "updateHero", Hero = hero });
            EnsureSuccess(response);
            return response.Message;
        });
    }

    private async Task RunAsync(Func<Task<string>> action)
    {
        RefreshButton.IsEnabled = false;
        WorkspaceTabs.IsEnabled = false;
        ActivityProgress.Visibility = Visibility.Visible;
        SetStatus("正在处理，请稍候……", true);
        StatusDot.Fill = new SolidColorBrush(Color.FromRgb(251, 191, 36));
        try
        {
            SetStatus(await action(), true);
        }
        catch (TimeoutException)
        {
            SetStatus("连接超时：请确认游戏已启动、桥接 Mod 已加载，并且已经进入游戏存档。", false);
        }
        catch (Exception exception)
        {
            SetStatus($"操作失败：{exception.Message}", false);
        }
        finally
        {
            _loadingControls = false;
            RefreshButton.IsEnabled = true;
            WorkspaceTabs.IsEnabled = true;
            ActivityProgress.Visibility = Visibility.Collapsed;
        }
    }

    private void SetStatus(string message, bool success)
    {
        StatusText.Text = message;
        StatusDot.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(success ? "#22C55E" : "#EF4444"));
    }

    private static AffixEdit CloneAffix(AffixEdit value) => new()
    {
        Id = value.Id, Quality = value.Quality, QualityName = value.QualityName,
        Name = value.Name, Level = value.Level, Value = value.Value,
        ValueRanges = value.ValueRanges.Select(range => new AffixValueRange
        {
            Level = range.Level, Minimum = range.Minimum, Maximum = range.Maximum
        }).ToList()
    };

    private static void CommitGrid(DataGrid grid)
    {
        grid.CommitEdit(DataGridEditingUnit.Cell, true);
        grid.CommitEdit(DataGridEditingUnit.Row, true);
    }

    private static bool HasValidationError(DependencyObject element)
    {
        if (Validation.GetHasError(element))
            return true;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
            if (HasValidationError(VisualTreeHelper.GetChild(element, index)))
                return true;
        return false;
    }

    private static void EnsureSuccess(EditorResponse response)
    {
        if (!response.Success) throw new InvalidOperationException(response.Message);
    }

    private static int ParseInt(string value, string name) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result)
            ? result : throw new FormatException($"{name}必须是整数。");

    private static float ParseFloat(string value, string name) =>
        float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result)
            ? result : throw new FormatException($"{name}必须是数字（小数点使用 .）。");
}
