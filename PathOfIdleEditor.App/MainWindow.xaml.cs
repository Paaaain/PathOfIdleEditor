using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Input;

namespace PathOfIdleEditor.App;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<AffixEdit> _affixes = new();
    private readonly ObservableCollection<EquipmentSocketEdit> _equipmentSockets = new();
    private readonly ICollectionView _affixView;
    private readonly PropertyGroupDescription _affixGrouping = new(nameof(AffixEdit.QualityName));
    private readonly HashSet<Button> _affixAddButtons = new();
    private EditorSnapshot? _snapshot;
    private EquipmentRules? _equipmentRules;
    private ICollectionView? _equipmentView;
    private ICollectionView? _inventoryTemplateView;
    private List<InventoryTemplateGroup> _inventoryTemplateGroups = new();
    private ICollectionView? _inventoryView;
    private readonly Dictionary<HeroEdit, Dictionary<int, List<SkillOption>>> _talentSkillOptionCatalogs = new();
    private bool _loadingControls;
    private int _rulesRequestVersion;
    private bool _updatingAffixChoices;
    private bool _updatingSocketChoices;
    private bool _updatingRuneQuality;
    private readonly List<RuleOption> _runeQualityOptions = new();
    private bool _isBusy;

    public MainWindow()
    {
        InitializeComponent();
        EquipmentSocketItems.ItemsSource = _equipmentSockets;
        _affixView = CollectionViewSource.GetDefaultView(_affixes);
        _affixView.GroupDescriptions.Add(_affixGrouping);
        AffixesGrid.ItemsSource = _affixView;
        _affixes.CollectionChanged += (_, _) => RefreshAffixActions();
        PreviewKeyDown += (_, e) =>
        {
            if (_isBusy)
                e.Handled = true;
        };
        AffixesGrid.SizeChanged += (_, _) => ResizeAffixColumns();
        ResizeAffixColumns();
    }

    // DataGrid 在初次布局时会忽略 XAML 里的像素列宽，因此按窗口可用宽度显式分配列宽。
    private static readonly (double Ratio, double Minimum)[] AffixColumnLayout =
    {
        (3.0, 120),  // 词条（点击替换）
        (0.8, 44),   // 类别
        (0.8, 44),   // 等级
        (1.0, 66),   // 数值
        (2.2, 100),  // 数值范围
        (0.7, 40)    // ID
    };

    private void ResizeAffixColumns()
    {
        var columns = AffixesGrid.Columns;
        if (columns.Count != AffixColumnLayout.Length + 1)
            return;
        const double deleteColumnWidth = 76;
        var available = AffixesGrid.ActualWidth - deleteColumnWidth;
        if (available <= 0)
            return;
        var totalRatio = AffixColumnLayout.Sum(item => item.Ratio);
        var totalMinimum = AffixColumnLayout.Sum(item => item.Minimum);
        // 先保证各列最小宽度，剩余空间按比例分配；空间不足时整体等比压缩，避免出现横向滚动。
        var compress = available < totalMinimum ? available / totalMinimum : 1;
        var extra = Math.Max(0, available - totalMinimum * compress);
        for (var index = 0; index < AffixColumnLayout.Length; index++)
        {
            var (ratio, minimum) = AffixColumnLayout[index];
            var baseWidth = minimum * compress;
            var width = baseWidth + extra * ratio / totalRatio;
            columns[index].MinWidth = Math.Floor(baseWidth);
            columns[index].Width = new DataGridLength(width, DataGridLengthUnitType.Pixel);
        }
        columns[AffixColumnLayout.Length].Width = new DataGridLength(deleteColumnWidth, DataGridLengthUnitType.Pixel);
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await RunAsync(async () =>
        {
            await RefreshSnapshotAsync();
            return $"已读取当前游戏：{_snapshot!.EquipmentTemplates.Count} 个装备模板，{_snapshot.Inventory.BagItems.Count} 组背包物品，{_snapshot.Heroes.Count} 名角色。";
        }, refreshAfterSuccess: false);
    }

    private async Task RefreshSnapshotAsync(EditorSnapshot? snapshot = null)
    {
        ++_rulesRequestVersion;
        var selectedHeroId = (HeroCombo.SelectedItem as HeroEdit)?.UniqueId;
        var selectedTemplateId = (EquipmentTemplateCombo.SelectedItem as EquipmentTemplate)?.Id;
        var selectedQuality = (QualityCombo.SelectedItem as RuleOption)?.Value;
        var selectedLevel = EquipmentLevelCombo.SelectedItem as int?;
        if (snapshot == null)
        {
            var response = await BridgeClient.SendAsync(new EditorRequest { Action = "snapshot" });
            EnsureSuccess(response);
            snapshot = response.Snapshot ?? throw new InvalidDataException("桥接没有返回游戏数据。");
        }

        _loadingControls = true;
        try
        {
            _snapshot = snapshot;
            _talentSkillOptionCatalogs.Clear();
            foreach (var template in _snapshot.EquipmentTemplates)
                template.Presentation = ResolveIcon(_snapshot.Icons, template.IconKey);
            _equipmentView = CollectionViewSource.GetDefaultView(_snapshot.EquipmentTemplates);
            QualityCombo.ItemsSource = _snapshot.EquipmentQualities;
            QualityCombo.SelectedItem = _snapshot.EquipmentQualities.FirstOrDefault(item => item.Value == selectedQuality)
                ?? _snapshot.EquipmentQualities.FirstOrDefault();
            EquipmentLevelCombo.ItemsSource = _snapshot.EquipmentLevels;
            EquipmentLevelCombo.SelectedItem = selectedLevel.HasValue && _snapshot.EquipmentLevels.Contains(selectedLevel.Value)
                ? selectedLevel.Value : _snapshot.EquipmentLevels.FirstOrDefault();
            EquipmentTemplateCombo.ItemsSource = _equipmentView;
            BlessingLevelCombo.ItemsSource = _snapshot.BlessingLevels;
            HeroQualityCombo.ItemsSource = _snapshot.HeroQualities;
            HeroCombo.ItemsSource = _snapshot.Heroes;
            BindInventory(_snapshot.Inventory);
            BindLord(_snapshot.Lord);
            HeroCombo.SelectedItem = _snapshot.Heroes.FirstOrDefault(item => item.UniqueId == selectedHeroId)
                ?? _snapshot.Heroes.FirstOrDefault();
            RefreshEquipmentTemplates();
            var selectedTemplate = _snapshot.EquipmentTemplates.FirstOrDefault(item => item.Id == selectedTemplateId);
            if (selectedTemplate != null && _equipmentView.Contains(selectedTemplate))
                EquipmentTemplateCombo.SelectedItem = selectedTemplate;
        }
        finally
        {
            _loadingControls = false;
        }
        await LoadEquipmentRulesAsync(throwOnError: true);
    }

    private void BindInventory(InventorySnapshot inventory)
    {
        // 桥接返回的是全新快照；用稳定字段恢复选项，避免添加后跳回当前类型的第一项。
        var selectedTemplate = (InventoryTemplateCombo.SelectedItem as InventoryTemplateGroup)?.SelectedOption;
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
        _inventoryTemplateGroups = inventory.AvailableItems
            .GroupBy(item => (item.Type, item.Id, item.Name))
            .Select(group => new InventoryTemplateGroup(
                group.OrderBy(item => item.Level)
                    .ThenBy(item => item.Quality)
                    .ThenBy(item => item.LevelDescription, StringComparer.Ordinal).ToList()))
            .OrderBy(group => group.SelectedOption.Type)
            .ThenBy(group => group.SelectedOption.Id)
            .ThenBy(group => group.SelectedOption.Quality)
            .ToList();
        _inventoryTemplateView = CollectionViewSource.GetDefaultView(_inventoryTemplateGroups);
        _inventoryView = CollectionViewSource.GetDefaultView(inventory.BagItems);
        InventoryTemplateCombo.ItemsSource = _inventoryTemplateView;
        InventoryGrid.ItemsSource = _inventoryView;
        RefreshInventoryFilters();

        if (selectedTemplate != null)
        {
            var restoredGroup = _inventoryTemplateGroups.FirstOrDefault(group =>
                group.SelectedOption.Type == selectedTemplate.Type && group.SelectedOption.Id == selectedTemplate.Id &&
                group.SelectedOption.Name == selectedTemplate.Name);
            var restoredOption = restoredGroup?.Options.FirstOrDefault(option =>
                option.Quality == selectedTemplate.Quality && option.Level == selectedTemplate.Level &&
                option.LevelDescription == selectedTemplate.LevelDescription);
            if (restoredGroup != null && restoredOption != null)
            {
                restoredGroup.SelectedOption = restoredOption;
                if (_inventoryTemplateView.Contains(restoredGroup))
                    InventoryTemplateCombo.SelectedItem = restoredGroup;
            }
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
        RefreshRuneQualityFilter(type);
        var runeQuality = type == 3 ? GetSelectedRuneQuality() : -1;
        // 选定符文品质后，可添加列表也切到该品质，保持一致。
        if (runeQuality >= 0)
            foreach (var group in _inventoryTemplateGroups)
                if (group.Options.FirstOrDefault(option => option.Type == type && option.Quality == runeQuality) is { } match)
                    group.SelectedOption = match;
        var templateKeyword = InventoryTemplateSearchText.Text.Trim();
        var bagKeyword = InventorySearchText.Text.Trim();
        _inventoryTemplateView.Filter = item => item is InventoryTemplateGroup group &&
            group.Options.Any(template => template.Type == type &&
                !(template.Type == 1 && template.Id is 1 or 2 or 3) &&
                (runeQuality < 0 || template.Quality == runeQuality) &&
                (string.IsNullOrWhiteSpace(templateKeyword) ||
                 template.Name.Contains(templateKeyword, StringComparison.CurrentCultureIgnoreCase) ||
                 template.NameSuffix.Contains(templateKeyword, StringComparison.CurrentCultureIgnoreCase) ||
                 template.Id.ToString(CultureInfo.InvariantCulture).Contains(templateKeyword, StringComparison.OrdinalIgnoreCase) ||
                 template.LevelDescription.Contains(templateKeyword, StringComparison.CurrentCultureIgnoreCase)));
        _inventoryView.Filter = item => item is InventoryItemEdit inventoryItem && inventoryItem.Type == type &&
            !(inventoryItem.Type == 1 && inventoryItem.Id is 1 or 2 or 3) &&
            (runeQuality < 0 || inventoryItem.Quality == runeQuality) &&
            (string.IsNullOrWhiteSpace(bagKeyword) ||
             inventoryItem.Name.Contains(bagKeyword, StringComparison.CurrentCultureIgnoreCase) ||
             inventoryItem.Id.ToString(CultureInfo.InvariantCulture).Contains(bagKeyword, StringComparison.OrdinalIgnoreCase));
        _inventoryTemplateView.Refresh();
        _inventoryView.Refresh();
    }

    private int GetSelectedRuneQuality() => (RuneQualityCombo.SelectedItem as RuleOption)?.Value ?? -1;

    private void RuneQualityCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingRuneQuality)
            return;
        RefreshInventoryFilters();
        if (InventoryGrid.SelectedItem != null && !_inventoryView!.Contains(InventoryGrid.SelectedItem))
            InventoryGrid.SelectedItem = null;
    }

    // 符文按品质分段：选项来自背包与可添加列表中的实际品质。
    private void RefreshRuneQualityFilter(int type)
    {
        RuneQualityFilter.Visibility = type == 3 ? Visibility.Visible : Visibility.Collapsed;
        if (type != 3)
            return;
        var qualities = new Dictionary<int, string>();
        void Register(int quality, string name) =>
            qualities[quality] = string.IsNullOrWhiteSpace(name) ? $"品级 {quality}" : name;
        if (_inventoryView?.SourceCollection is IEnumerable<InventoryItemEdit> bagItems)
            foreach (var item in bagItems)
                if (item.Type == 3)
                    Register(item.Quality, item.QualityName);
        foreach (var template in _inventoryTemplateGroups.SelectMany(group => group.Options))
            if (template.Type == 3)
                Register(template.Quality, template.QualityName);
        var previous = GetSelectedRuneQuality();
        var desired = qualities
            .OrderBy(pair => pair.Key)
            .Select(pair => new RuleOption { Value = pair.Key, Name = pair.Value })
            .Prepend(new RuleOption { Value = -1, Name = "全部品质" })
            .ToList();
        // 品质集合未变化时保留现有选项对象，避免已选中的项因重建而失效。
        if (_runeQualityOptions.Count == desired.Count &&
            _runeQualityOptions.Zip(desired).All(pair =>
                pair.First.Value == pair.Second.Value && pair.First.Name == pair.Second.Name))
            return;
        _runeQualityOptions.Clear();
        _runeQualityOptions.AddRange(desired);
        _updatingRuneQuality = true;
        try
        {
            RuneQualityCombo.ItemsSource = null;
            RuneQualityCombo.ItemsSource = _runeQualityOptions;
            RuneQualityCombo.SelectedItem = _runeQualityOptions.FirstOrDefault(option => option.Value == previous)
                ?? _runeQualityOptions[0];
        }
        finally
        {
            _updatingRuneQuality = false;
        }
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
            var group = InventoryTemplateCombo.SelectedItem as InventoryTemplateGroup
                ?? throw new InvalidOperationException("请选择要增加的物品。");
            var template = group.SelectedOption;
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
        if (sender == QualityCombo || sender == EquipmentTypeCombo || sender == EquipmentJobCombo || sender == EquipmentSetCombo)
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
            EquipmentTypeFilter.Visibility = hasSets ? Visibility.Collapsed : Visibility.Visible;
            var selectedType = (EquipmentTypeCombo.SelectedItem as RuleOption)?.Value ?? -1;
            var types = qualityTemplates.GroupBy(item => item.Part).OrderBy(group => group.Key)
                .Select(group => new RuleOption { Value = group.Key, Name = group.First().PartName })
                .Prepend(new RuleOption { Value = -1, Name = "全部类型" }).ToList();
            EquipmentTypeCombo.ItemsSource = types;
            EquipmentTypeCombo.SelectedItem = types.FirstOrDefault(item => item.Value == selectedType) ?? types[0];
            selectedType = ((RuleOption)EquipmentTypeCombo.SelectedItem).Value;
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
                (hasSets || selectedType == -1 || equipment.Part == selectedType) &&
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
        _affixGrouping.GroupNames.Clear();
        _affixes.Clear();
        RefreshAffixActions();
        EquipmentForgeLevelCombo.ItemsSource = null;
        EquipmentSocketCombo.ItemsSource = null;
        EquipmentForgeLevelCombo.IsEnabled = false;
        EquipmentSocketCombo.IsEnabled = false;
        GenerateEquipmentButton.IsEnabled = false;
        SocketRuleText.Text = "";
        _equipmentSockets.Clear();
        AffixRuleText.Text = message;
    }

    private async Task LoadEquipmentRulesAsync(bool throwOnError = false)
    {
        var previousSocketTypes = _equipmentSockets.Select(slot => slot.SelectedType).ToList();
        var requestVersion = ++_rulesRequestVersion;
        _equipmentRules = null;
        _affixGrouping.GroupNames.Clear();
        GenerateEquipmentButton.IsEnabled = false;
        EquipmentForgeLevelCombo.IsEnabled = false;
        EquipmentSocketCombo.IsEnabled = false;
        _equipmentSockets.Clear();
        _affixes.Clear();
        RefreshAffixActions();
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
            var sockets = _equipmentRules.CanAddSockets
                ? _equipmentRules.AllowedSocketCounts
                    .Select(count => new RuleOption { Value = count, Name = $"{count}孔" })
                    .Prepend(new RuleOption { Value = -1, Name = "随机" }).ToList()
                // 等级不足时不允许开孔：只保留 0 孔，默认选中且不可切换。
                : new List<RuleOption> { new() { Value = 0, Name = "0孔" } };
            _updatingSocketChoices = true;
            try
            {
                EquipmentSocketCombo.ItemsSource = sockets;
                EquipmentSocketCombo.SelectedItem = _equipmentRules.CanAddSockets
                    ? sockets.FirstOrDefault(item => item.Value == previousSocketCount) ?? sockets[0]
                    : sockets[0];
            }
            finally
            {
                _updatingSocketChoices = false;
            }
            EquipmentSocketCombo.IsEnabled = _equipmentRules.CanAddSockets && _equipmentRules.AllowedSocketCounts.Count > 0;
            EquipmentSocketCombo.ToolTip = _equipmentRules.CanAddSockets
                ? "保留游戏原生随机孔数，或指定孔数后逐孔选择样式。"
                : $"装备等级低于开孔等级 {_equipmentRules.SocketLevelRequirement}，不能添加符文孔。";
            RefreshEquipmentSockets(previousSocketTypes);
            using (_affixView.DeferRefresh())
            {
                _affixGrouping.GroupNames.Clear();
                foreach (var pair in _equipmentRules.AffixQualityLimits.OrderBy(pair => pair.Key))
                    if (pair.Value > 0)
                        _affixGrouping.GroupNames.Add(_equipmentRules.AffixQualityNames.GetValueOrDefault(pair.Key)
                            ?? $"档位 {pair.Key}");
            }
            _affixes.Clear();
            foreach (var affix in _equipmentRules.GeneratedAffixes)
            {
                // 初始词条统一使用最高等级，数值默认取该等级最大值；无范围的特殊词条保持原生随机。
                var editableAffix = CloneAffix(affix);
                editableAffix.Level = _equipmentRules.MaximumAffixLevel;
                editableAffix.Value = editableAffix.ValueRanges
                    .FirstOrDefault(item => item.Level == editableAffix.Level)?.Maximum;
                _affixes.Add(editableAffix);
            }
            RefreshAffixActions();
            var qualityLimits = string.Join("，", _equipmentRules.AffixQualityLimits
                .OrderBy(pair => pair.Key)
                .Select(pair => $"{(_equipmentRules.AffixQualityNames.TryGetValue(pair.Key, out var name) ? name : $"档位 {pair.Key}")}最多 {pair.Value} 条"));
            var maximumForgeLevel = _equipmentRules.AllowedForgeLevels.Max();
            AffixRuleText.Text = $"游戏规则：锻造等级 0-{maximumForgeLevel}；总计最多 {_equipmentRules.MaximumAffixCount} 条；{qualityLimits}；词条等级 {_equipmentRules.MaximumAffixLevel}（只读）；合法候选 {_equipmentRules.AllowedAffixes.Count} 条；有范围的数值需输入该等级范围内的整数、默认取最大值、留空则由游戏随机，特殊词条仅使用原生随机。";
            GenerateEquipmentButton.IsEnabled = true;
            SetStatus("已根据当前装备、品级和等级刷新游戏规则。", true);
        }
        catch (Exception exception)
        {
            if (requestVersion != _rulesRequestVersion)
                return;
            ClearEquipmentRules($"无法读取规则：{exception.Message}");
            if (throwOnError)
                throw;
            SetStatus($"读取装备规则失败：{exception.Message}", false);
        }
    }

    private void EquipmentSocketCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updatingSocketChoices)
            RefreshEquipmentSockets(_equipmentSockets.Select(slot => slot.SelectedType).ToList());
    }

    private void RefreshEquipmentSockets(List<int> previousTypes)
    {
        _equipmentSockets.Clear();
        if (_equipmentRules == null)
            return;
        if (!_equipmentRules.CanAddSockets)
        {
            var levelText = EquipmentLevelCombo.SelectedItem is int level ? level.ToString(CultureInfo.InvariantCulture) : "当前";
            SocketRuleText.Text = $"装备等级 {levelText} 低于开孔等级 {_equipmentRules.SocketLevelRequirement}，无法添加符文孔，固定为 0 孔。";
            return;
        }
        if (_equipmentRules.AllowedSocketCounts.Count == 0)
        {
            SocketRuleText.Text = "桥接未提供符文孔规则，请更新桥接 DLL。当前仅保留原生随机。";
            return;
        }
        var summary = $"开孔等级 {_equipmentRules.SocketLevelRequirement}，手动可选 0-{_equipmentRules.AllowedSocketCounts.Max()} 孔（不受掉落孔数限制）。";
        if (_equipmentRules.AllowedSocketTypes.Count == 0)
        {
            SocketRuleText.Text = summary + " 逐孔样式需更新桥接 DLL；当前使用原生随机样式。";
            return;
        }
        if (EquipmentSocketCombo.SelectedItem is not RuleOption { Value: > 0 } count)
        {
            SocketRuleText.Text = summary + " 选择固定孔数后可逐孔指定样式；随机孔数同时保留原生样式。";
            return;
        }
        var options = _equipmentRules.AllowedSocketTypes
            .Prepend(new RuleOption { Value = -1, Name = "原生随机" }).ToList();
        for (var index = 0; index < count.Value; index++)
        {
            var previous = index < previousTypes.Count ? previousTypes[index] : -1;
            _equipmentSockets.Add(new EquipmentSocketEdit
            {
                Name = $"第 {index + 1} 孔",
                Options = options,
                SelectedType = options.Any(option => option.Value == previous) ? previous : -1
            });
        }
        SocketRuleText.Text = summary + " 按顺序选择每个孔的样式。";
    }

    private List<AffixOption> GetAvailableAffixes(AffixEdit? replacing = null, string? qualityName = null)
    {
        if (_equipmentRules == null || (replacing == null && _affixes.Count >= _equipmentRules.MaximumAffixCount))
            return new();
        return _equipmentRules.AllowedAffixes
            .Where(option => (replacing == null || option.Quality == replacing.Quality) &&
                (qualityName == null || option.QualityName == qualityName) &&
                !_affixes.Any(affix => !ReferenceEquals(affix, replacing) && affix.Id == option.Id) &&
                _equipmentRules.AffixQualityLimits.TryGetValue(option.Quality, out var limit) &&
                _affixes.Count(affix => !ReferenceEquals(affix, replacing) && affix.Quality == option.Quality) < limit)
            .OrderBy(option => option.Quality)
            .ThenBy(option => option.Id)
            .GroupBy(option => option.Id)
            .Select(group => group.First())
            .ToList();
    }

    private void RefreshAffixActions()
    {
        foreach (var button in _affixAddButtons)
            button.Visibility = button.DataContext is CollectionViewGroup group &&
                GetAvailableAffixes(qualityName: group.Name?.ToString()).Count > 0
                ? Visibility.Visible : Visibility.Collapsed;
        // 没有其他候选时禁用替换下拉框，避免打开一个只含当前项的下拉。
        foreach (var affix in _affixes)
            affix.HasReplacementCandidates = GetAvailableAffixes(affix).Any(option => option.Id != affix.Id);
    }

    private void AffixAddButton_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
        {
            _affixAddButtons.Add(button);
            RefreshAffixActions();
        }
    }

    private void AffixAddButton_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
            _affixAddButtons.Remove(button);
    }

    private void AffixReplacement_DropDownOpened(object sender, EventArgs e)
    {
        if (sender is not ComboBox { DataContext: AffixEdit affix } combo)
            return;
        _updatingAffixChoices = true;
        try
        {
            var options = GetAvailableAffixes(affix);
            if (!options.Any(option => option.Id == affix.Id))
                options.Insert(0, new AffixOption { Id = affix.Id, Quality = affix.Quality, Name = affix.Name });
            combo.ItemsSource = options;
            combo.SelectedItem = options.FirstOrDefault(option => option.Id == affix.Id);
        }
        finally
        {
            _updatingAffixChoices = false;
        }
    }

    private void AffixReplacement_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingAffixChoices ||
            sender is not ComboBox { DataContext: AffixEdit affix, SelectedItem: AffixOption option } ||
            option.Id == affix.Id || !_affixes.Contains(affix))
            return;
        if (HasValidationError(AffixesGrid))
        {
            SetStatus("当前词条数据无效，请刷新游戏规则后再替换。", false);
            AffixReplacement_DropDownOpened(sender, EventArgs.Empty);
            return;
        }
        if (!GetAvailableAffixes(affix).Any(candidate => candidate.Id == option.Id && candidate.Quality == option.Quality))
        {
            SetStatus("该词条已不可用于当前行，请重新打开下拉框。", false);
            AffixReplacement_DropDownOpened(sender, EventArgs.Empty);
            return;
        }
        var replacement = CreateAffix(option, affix.Level);
        _affixes[_affixes.IndexOf(affix)] = replacement;
        AffixesGrid.SelectedItem = replacement;
        SetStatus($"已将“{affix.DisplayName}”替换为“{option.DisplayName}”，等级保留，数值按新词条重新设置。", true);
    }

    private void AffixValue_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not TextBox { DataContext: AffixEdit affix } textBox)
            return;
        var range = affix.ValueRanges.FirstOrDefault(item => item.Level == affix.Level);
        if (range == null)
        {
            // 特殊随机词条没有可编辑的数值端点，必须留空使用游戏原生随机。
            affix.Value = null;
            textBox.IsEnabled = false;
            textBox.ToolTip = "该词条没有可用的数值范围，使用游戏原生随机。";
            return;
        }
        textBox.IsEnabled = true;
        textBox.ToolTip = $"需在 {range.Minimum}-{range.Maximum} 之间，默认取最大值，留空则由游戏随机。";
    }

    private static AffixEdit CreateAffix(AffixOption option, int level) => new()
    {
        Id = option.Id,
        Quality = option.Quality,
        QualityName = option.QualityName,
        Name = option.Name,
        ValueRanges = option.ValueRanges.Select(range => new AffixValueRange
        {
            Level = range.Level, Minimum = range.Minimum, Maximum = range.Maximum
        }).ToList(),
        Level = level
    };

    private void AddAffixButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: CollectionViewGroup group })
            return;
        if (HasValidationError(AffixesGrid))
        {
            SetStatus("当前词条数据无效，请刷新游戏规则后再添加。", false);
            return;
        }
        var option = GetAvailableAffixes(qualityName: group.Name?.ToString()).FirstOrDefault();
        if (option == null || _equipmentRules == null)
        {
            RefreshAffixActions();
            SetStatus("当前规则下没有可继续添加的词条。", false);
            return;
        }
        var added = CreateAffix(option, _equipmentRules.MaximumAffixLevel);
        var previousIndex = -1;
        for (var index = 0; index < _affixes.Count; index++)
            if (_affixes[index].Quality == option.Quality)
                previousIndex = index;
        _affixes.Insert(previousIndex < 0 ? _affixes.Count : previousIndex + 1, added);
        AffixesGrid.SelectedItem = added;
        AffixesGrid.ScrollIntoView(added);
        SetStatus($"已添加“{option.DisplayName}”，可通过下拉框替换。", true);
    }

    private void RemoveAffixButton_Click(object sender, RoutedEventArgs e)
    {
        var affix = (sender as Button)?.DataContext as AffixEdit ?? AffixesGrid.SelectedItem as AffixEdit;
        if (affix == null || !_affixes.Contains(affix))
        {
            SetStatus("请先在词条表格中选择要删除的一行。", false);
            return;
        }
        _affixes.Remove(affix);
        SetStatus($"已从待生成装备中删除“{affix.DisplayName}”。", true);
    }

    private async void GenerateEquipmentButton_Click(object sender, RoutedEventArgs e)
    {
        await RunAsync(async () =>
        {
            CommitGrid(AffixesGrid);
            if (HasValidationError(AffixesGrid))
                throw new InvalidOperationException("词条数据无效，请刷新游戏规则并重新选择数值。");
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
            // 等级不足时固定 0 孔，界面也会禁用选择。
            int? socketCount = !_equipmentRules.CanAddSockets ? 0 : socketOption.Value == -1 ? null : socketOption.Value;
            if (socketCount.HasValue && !_equipmentRules.AllowedSocketCounts.Contains(socketCount.Value))
                throw new InvalidOperationException("符文孔数量不适用于当前装备品质和等级。");
            List<int?>? socketTypes = null;
            if (_equipmentRules.CanAddSockets && socketCount.HasValue && _equipmentRules.AllowedSocketTypes.Count > 0)
            {
                if (_equipmentSockets.Count != socketCount.Value)
                    throw new InvalidOperationException("符文孔样式与孔数不一致，请重新选择孔数。");
                socketTypes = _equipmentSockets.Select(slot => slot.SelectedType == -1 ? (int?)null : slot.SelectedType).ToList();
                if (socketTypes.Any(type => type.HasValue && !_equipmentRules.AllowedSocketTypes.Any(option => option.Value == type.Value)))
                    throw new InvalidOperationException("存在无效的符文孔样式，请重新选择。");
            }
            // UI 先给出即时反馈；桥接层收到请求后仍会按最新游戏规则再次验证。
            foreach (var affix in _affixes)
                if (affix.Level < 1 || affix.Level > _equipmentRules.MaximumAffixLevel)
                    throw new InvalidOperationException($"词条 {affix.Id} 的合法等级为 1-{_equipmentRules.MaximumAffixLevel}。");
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
                    SocketTypes = socketTypes,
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
            try
            {
                await RefreshSnapshotAsync(response.Snapshot);
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException($"角色修改已成功，但刷新失败：{exception.Message}。请勿重复提交，请点击连接 / 刷新重试。", exception);
            }
            return response.Message;
        }, refreshAfterSuccess: false);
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
        var basicSkillIds = hero.TalentSlots
            .Where(item => item.Category == "基础技能")
            .Select(item => item.SkillId)
            .ToHashSet();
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
                    (!option.IsCurrentOnly && !basicSkillIds.Contains(option.SkillId) &&
                     !selectedSkillIds.Contains(option.SkillId)))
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

    private async Task RunAsync(Func<Task<string>> action, bool refreshAfterSuccess = true)
    {
        if (_isBusy)
            return;
        _isBusy = true;
        var editSucceeded = false;
        RefreshButton.IsEnabled = false;
        WorkspaceTabs.IsHitTestVisible = false;
        ActivityProgress.Visibility = Visibility.Visible;
        SetStatus("正在处理，请稍候……", true);
        StatusDot.Fill = new SolidColorBrush(Color.FromRgb(251, 191, 36));
        try
        {
            var message = await action();
            if (refreshAfterSuccess)
            {
                editSucceeded = true;
                SetStatus("修改已成功，正在刷新游戏数据……", true);
                await RefreshSnapshotAsync();
                message += " 已刷新。";
            }
            SetStatus(message, true);
        }
        catch (TimeoutException)
        {
            SetStatus(editSucceeded
                ? "修改已成功，但刷新超时。请勿重复提交，请点击连接 / 刷新重试。"
                : "连接超时：请确认游戏已启动、桥接 Mod 已加载，并且已经进入游戏存档。", false);
        }
        catch (Exception exception)
        {
            SetStatus(editSucceeded
                ? $"修改已成功，但刷新失败：{exception.Message}。请勿重复提交，请点击连接 / 刷新重试。"
                : $"操作失败：{exception.Message}", false);
        }
        finally
        {
            _loadingControls = false;
            RefreshButton.IsEnabled = true;
            WorkspaceTabs.IsHitTestVisible = true;
            _isBusy = false;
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
