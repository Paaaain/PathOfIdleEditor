using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace PathOfIdleEditor.App;

// 装备词条表格。装备生成器和角色装备共用同一套编辑逻辑：
// 前者按游戏预览填充默认词条，后者按存档中该装备的真实词条、等级和数值填充。
public partial class AffixEditorView : UserControl
{
    private readonly PropertyGroupDescription _affixGrouping = new(nameof(AffixEdit.QualityName));
    private readonly HashSet<Button> _affixAddButtons = new();
    private readonly ICollectionView _affixView;
    private bool _updatingAffixChoices;

    public AffixEditorView()
    {
        InitializeComponent();
        _affixView = CollectionViewSource.GetDefaultView(Affixes);
        _affixView.GroupDescriptions.Add(_affixGrouping);
        AffixGrid.ItemsSource = _affixView;
        Affixes.CollectionChanged += (_, _) => RefreshAffixActions();
        AffixGrid.SizeChanged += (_, _) => ResizeAffixColumns();
        Loaded += (_, _) => ResizeAffixColumns();
    }

    public ObservableCollection<AffixEdit> Affixes { get; } = new();

    // 当前正在编辑的装备词条规则；为 null 表示尚未读取或已清空。
    public EquipmentRules? Rules { get; private set; }

    // 需要反馈给窗口底部状态栏时使用；第二个参数表示是否为成功信息。
    public Action<string, bool>? StatusReporter { get; set; }

    // DataGrid 在初次布局时会忽略 XAML 里的像素列宽，因此按可用宽度显式分配列宽。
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
        var columns = AffixGrid.Columns;
        if (columns.Count != AffixColumnLayout.Length + 1)
            return;
        const double deleteColumnWidth = 76;
        var available = AffixGrid.ActualWidth - deleteColumnWidth;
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

    public void SetRuleText(string text) => RuleText.Text = text;

    public void Clear(string message)
    {
        Rules = null;
        _affixGrouping.GroupNames.Clear();
        Affixes.Clear();
        RefreshAffixActions();
        RuleText.Text = message;
    }

    // 生成新装备：词条等级统一取当前上限，数值默认取该等级最大值，无范围的特殊词条保持原生随机。
    public void LoadGeneratedRules(EquipmentRules rules)
    {
        Rules = rules;
        using (_affixView.DeferRefresh())
            ApplyGrouping(rules);
        Affixes.Clear();
        foreach (var affix in rules.GeneratedAffixes)
        {
            var editable = CloneAffix(affix);
            editable.Level = rules.MaximumAffixLevel;
            editable.Value = editable.ValueRanges
                .FirstOrDefault(item => item.Level == editable.Level)?.Maximum;
            Affixes.Add(editable);
        }
        RefreshAffixActions();
    }

    // 已有装备：保留存档中的词条、等级和数值，不重新随机，也不改动固定特殊词条。
    public void LoadExistingRules(EquipmentRules rules)
    {
        Rules = rules;
        using (_affixView.DeferRefresh())
            ApplyGrouping(rules);
        Affixes.Clear();
        foreach (var affix in rules.GeneratedAffixes)
            Affixes.Add(CloneAffix(affix));
        RefreshAffixActions();
    }

    private void ApplyGrouping(EquipmentRules rules)
    {
        _affixGrouping.GroupNames.Clear();
        foreach (var pair in rules.AffixQualityLimits.OrderBy(pair => pair.Key))
            if (pair.Value > 0)
                _affixGrouping.GroupNames.Add(rules.AffixQualityNames.GetValueOrDefault(pair.Key)
                    ?? $"档位 {pair.Key}");
    }

    // 通用规则说明；锻造等级等只与制作相关的信息由调用方补充在最前面。
    public static string DescribeAffixRules(EquipmentRules rules)
    {
        var qualityLimits = string.Join("，", rules.AffixQualityLimits
            .OrderBy(pair => pair.Key)
            .Select(pair => $"{rules.AffixQualityNames.GetValueOrDefault(pair.Key, $"档位 {pair.Key}")}最多 {pair.Value} 条"));
        return $"总计最多 {rules.MaximumAffixCount} 条；{qualityLimits}；词条等级 {rules.MaximumAffixLevel}（只读）；" +
            $"合法候选 {rules.AllowedAffixes.Count} 条；有范围的数值需输入该等级范围内的整数、默认取最大值、留空则由游戏随机，特殊词条仅使用原生随机。";
    }

    // 提交前统一校验，返回可直接发送给桥接层的副本；校验失败抛出给调用方的 RunAsync 处理。
    public List<AffixEdit> CollectAffixes()
    {
        if (Rules == null)
            throw new InvalidOperationException("尚未读取当前装备的词条规则，请重新选择装备。");
        GridHelpers.CommitEdits(AffixGrid);
        if (GridHelpers.HasValidationError(AffixGrid))
            throw new InvalidOperationException("词条数据无效，请刷新游戏规则并重新选择数值。");
        foreach (var affix in Affixes)
            if (affix.Level < 1 || affix.Level > Rules.MaximumAffixLevel)
                throw new InvalidOperationException($"词条 {affix.Id} 的合法等级为 1-{Rules.MaximumAffixLevel}。");
        return Affixes.Select(CloneAffix).ToList();
    }

    private List<AffixOption> GetAvailableAffixes(AffixEdit? replacing = null, string? qualityName = null)
    {
        if (Rules == null || (replacing == null && Affixes.Count >= Rules.MaximumAffixCount))
            return new();
        return Rules.AllowedAffixes
            .Where(option => (replacing == null || option.Quality == replacing.Quality) &&
                (qualityName == null || option.QualityName == qualityName) &&
                !Affixes.Any(affix => !ReferenceEquals(affix, replacing) && affix.Id == option.Id) &&
                Rules.AffixQualityLimits.TryGetValue(option.Quality, out var limit) &&
                Affixes.Count(affix => !ReferenceEquals(affix, replacing) && affix.Quality == option.Quality) < limit)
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
        // 没有其他候选时禁用替换下拉框，避免打开一个只含当前项的下拉；固定特殊词条始终只读。
        foreach (var affix in Affixes)
            affix.HasReplacementCandidates = GetAvailableAffixes(affix).Any(option => option.Id != affix.Id);
    }

    private void Report(string message, bool success) => StatusReporter?.Invoke(message, success);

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

    private void AffixReplacement_DropDownOpened(object? sender, EventArgs e)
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
            option.Id == affix.Id || !Affixes.Contains(affix))
            return;
        if (GridHelpers.HasValidationError(AffixGrid))
        {
            Report("当前词条数据无效，请刷新游戏规则后再替换。", false);
            AffixReplacement_DropDownOpened(sender, EventArgs.Empty);
            return;
        }
        if (!GetAvailableAffixes(affix).Any(candidate => candidate.Id == option.Id && candidate.Quality == option.Quality))
        {
            Report("该词条已不可用于当前行，请重新打开下拉框。", false);
            AffixReplacement_DropDownOpened(sender, EventArgs.Empty);
            return;
        }
        var replacement = CreateAffix(option, affix.Level);
        Affixes[Affixes.IndexOf(affix)] = replacement;
        AffixGrid.SelectedItem = replacement;
        Report($"已将“{affix.DisplayName}”替换为“{option.DisplayName}”，等级保留，数值按新词条重新设置。", true);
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
        if (GridHelpers.HasValidationError(AffixGrid))
        {
            Report("当前词条数据无效，请刷新游戏规则后再添加。", false);
            return;
        }
        var option = GetAvailableAffixes(qualityName: group.Name?.ToString()).FirstOrDefault();
        if (option == null || Rules == null)
        {
            RefreshAffixActions();
            Report("当前规则下没有可继续添加的词条。", false);
            return;
        }
        var added = CreateAffix(option, Rules.MaximumAffixLevel);
        var previousIndex = -1;
        for (var index = 0; index < Affixes.Count; index++)
            if (Affixes[index].Quality == option.Quality)
                previousIndex = index;
        Affixes.Insert(previousIndex < 0 ? Affixes.Count : previousIndex + 1, added);
        AffixGrid.SelectedItem = added;
        AffixGrid.ScrollIntoView(added);
        Report($"已添加“{option.DisplayName}”，可通过下拉框替换。", true);
    }

    private void RemoveAffixButton_Click(object sender, RoutedEventArgs e)
    {
        var affix = (sender as Button)?.DataContext as AffixEdit ?? AffixGrid.SelectedItem as AffixEdit;
        if (affix == null || !Affixes.Contains(affix))
        {
            Report("请先在词条表格中选择要删除的一行。", false);
            return;
        }
        Affixes.Remove(affix);
        Report($"已删除“{affix.DisplayName}”。", true);
    }

    internal static AffixEdit CloneAffix(AffixEdit value) => new()
    {
        Id = value.Id, Quality = value.Quality, QualityName = value.QualityName,
        Name = value.Name, Level = value.Level, Value = value.Value,
        ValueRanges = value.ValueRanges.Select(range => new AffixValueRange
        {
            Level = range.Level, Minimum = range.Minimum, Maximum = range.Maximum
        }).ToList()
    };
}

// DataGrid 编辑提交与校验树的固定写法，装备页面和词条控件共用。
internal static class GridHelpers
{
    internal static void CommitEdits(DataGrid grid)
    {
        grid.CommitEdit(DataGridEditingUnit.Cell, true);
        grid.CommitEdit(DataGridEditingUnit.Row, true);
    }

    internal static bool HasValidationError(DependencyObject element)
    {
        if (Validation.GetHasError(element))
            return true;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
            if (HasValidationError(VisualTreeHelper.GetChild(element, index)))
                return true;
        return false;
    }
}
