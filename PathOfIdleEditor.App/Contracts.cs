using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace PathOfIdleEditor.App;

public sealed class EditorRequest
{
    public string Action { get; set; } = "";
    public EquipmentEdit? Equipment { get; set; }
    public HeroEdit? Hero { get; set; }
    public InventoryItemEdit? InventoryItem { get; set; }
    public InventoryAddEdit? InventoryAdd { get; set; }
    public LordEdit? Lord { get; set; }
    public CurrencyEdit? Currency { get; set; }
}

public sealed class EditorResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = "";
    public EditorSnapshot? Snapshot { get; set; }
    public EquipmentRules? EquipmentRules { get; set; }
    public InventorySnapshot? Inventory { get; set; }
    public LordEdit? Lord { get; set; }
}

public sealed class EditorSnapshot
{
    public List<EquipmentTemplate> EquipmentTemplates { get; set; } = new();
    public List<RuleOption> EquipmentQualities { get; set; } = new();
    public List<int> EquipmentLevels { get; set; } = new();
    public List<int> BlessingLevels { get; set; } = new();
    public List<RuleOption> HeroQualities { get; set; } = new();
    public List<HeroEdit> Heroes { get; set; } = new();
    public Dictionary<int, TalentDefinition> TalentDefinitions { get; set; } = new();
    public Dictionary<string, IconDefinition> Icons { get; set; } = new();
    public InventorySnapshot Inventory { get; set; } = new();
    public LordEdit Lord { get; set; } = new();
}

public sealed class LordEdit
{
    public Dictionary<string, IconDefinition> Icons { get; set; } = new();
    public int Level { get; set; }
    public int MaximumLevel { get; set; }
    public List<LordJobEdit> Jobs { get; set; } = new();
    public List<LordJobLevelRule> JobLevelRules { get; set; } = new();
}

public sealed class LordJobLevelRule
{
    public int Level { get; set; }
    public int RequiredLordLevel { get; set; }
    public int TotalAttributePoints { get; set; }
    public int? TalentPoints { get; set; }
    public int? MasteryLevelCap { get; set; }
}

public sealed class LordJobEdit : INotifyPropertyChanged
{
    private int _level;
    public string IconKey { get; set; } = "";
    public string PortraitKey { get; set; } = "";
    [JsonIgnore] public IconDefinition? Presentation { get; set; }
    [JsonIgnore] public IconDefinition? Portrait { get; set; }
    [JsonIgnore] public BitmapSource? Icon => Presentation?.Icon;
    [JsonIgnore] public string IconFallback => string.IsNullOrEmpty(JobName) ? "?" : JobName[..1];
    [JsonIgnore] public string Name => JobName;
    [JsonIgnore] public string LevelLabel => $"Lv.{Level}";
    [JsonIgnore] public string Tooltip => $"{JobName}魔偶\n等级 {Level}/{MaximumLevel}\n{Presentation?.IconWarning}";
    public int JobId { get; set; }
    public string JobName { get; set; } = "";
    public int Level
    {
        get => _level;
        set
        {
            if (_level == value) return;
            _level = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Level)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LevelLabel)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Tooltip)));
        }
    }
    public int MaximumLevel { get; set; }
    public int RequiredLordLevel { get; set; }
    public int TotalAttributePoints { get; set; }
    public int Strength { get; set; }
    public int StrengthMinimum { get; set; }
    public int StrengthMaximum { get; set; }
    public int Dexterity { get; set; }
    public int DexterityMinimum { get; set; }
    public int DexterityMaximum { get; set; }
    public int Intelligence { get; set; }
    public int IntelligenceMinimum { get; set; }
    public int IntelligenceMaximum { get; set; }
    public List<LordJobAttributeRule> AttributeRules { get; set; } = new();
    public string StrengthRange => $"{StrengthMinimum}-{StrengthMaximum}";
    public string DexterityRange => $"{DexterityMinimum}-{DexterityMaximum}";
    public string IntelligenceRange => $"{IntelligenceMinimum}-{IntelligenceMaximum}";
    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class LordJobAttributeRule
{
    public int Level { get; set; }
    public int TotalAttributePoints { get; set; }
    public int StrengthMinimum { get; set; }
    public int StrengthMaximum { get; set; }
    public int DexterityMinimum { get; set; }
    public int DexterityMaximum { get; set; }
    public int IntelligenceMinimum { get; set; }
    public int IntelligenceMaximum { get; set; }
}

public sealed class InventorySnapshot
{
    public Dictionary<string, IconDefinition> Icons { get; set; } = new();
    public List<CurrencyEdit> Currencies { get; set; } = new();
    public List<InventoryTemplate> AvailableItems { get; set; } = new();
    public List<InventoryItemEdit> BagItems { get; set; } = new();
}

public sealed class InventoryTemplate
{
    public string IconKey { get; set; } = "";
    public string Description { get; set; } = "";
    [JsonIgnore] public IconDefinition? Presentation { get; set; }
    [JsonIgnore] public BitmapSource? Icon => Presentation?.Icon;
    [JsonIgnore] public string IconFallback => string.IsNullOrEmpty(Name) ? "?" : Name[..1];
    [JsonIgnore] public string LevelLabel => Level > 0 ? $"Lv.{Level}" : $"Q{Quality}";
    // 下拉框显示的选项标签：宝箱这类按等级区分，符文等按品级区分。
    [JsonIgnore] public string OptionLabel => Level > 0
        ? $"Lv.{Level}"
        : string.IsNullOrWhiteSpace(QualityName) ? $"品级 {Quality}" : QualityName;
    [JsonIgnore] public string NameSuffix => Type == 10 && Level > 0
        ? $"Lv.{Level}" : string.IsNullOrWhiteSpace(QualityName) ? $"品级 {Quality}" : QualityName;
    [JsonIgnore] public string Tooltip => $"{Display}\n{TypeName} · 品质 {Quality} · {NameSuffix}\n{Description}\n{Presentation?.IconWarning}";
    public int Type { get; set; }
    public string TypeName { get; set; } = "";
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Quality { get; set; }
    public string QualityName { get; set; } = "";
    public int Level { get; set; }
    public string LevelDescription { get; set; } = "";
    public string Display => string.IsNullOrWhiteSpace(LevelDescription)
        ? $"{Id} · {Name}"
        : $"{Id} · {Name} · {LevelDescription}";
}

public sealed class InventoryTemplateGroup : INotifyPropertyChanged
{
    private InventoryTemplate _selectedOption;

    public InventoryTemplateGroup(IReadOnlyList<InventoryTemplate> options)
    {
        Options = options;
        _selectedOption = options[0];
    }

    // 同一物品按等级或品级展开的多条候选合并为一行，用下拉框选择具体条目。
    public IReadOnlyList<InventoryTemplate> Options { get; }
    [JsonIgnore] public bool HasMultipleOptions => Options.Count > 1;
    public InventoryTemplate SelectedOption
    {
        get => _selectedOption;
        set
        {
            if (value == null || ReferenceEquals(_selectedOption, value) || !Options.Contains(value))
                return;
            _selectedOption = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedOption)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LevelLabel)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NameSuffix)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Tooltip)));
        }
    }

    [JsonIgnore] public string Name => SelectedOption.Name;
    [JsonIgnore] public string LevelLabel => SelectedOption.LevelLabel;
    [JsonIgnore] public string NameSuffix => SelectedOption.NameSuffix;
    [JsonIgnore] public string Tooltip => SelectedOption.Tooltip;
    [JsonIgnore] public IconDefinition? Presentation => SelectedOption.Presentation;
    [JsonIgnore] public BitmapSource? Icon => SelectedOption.Icon;
    [JsonIgnore] public string IconFallback => SelectedOption.IconFallback;
    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class InventoryItemEdit : INotifyPropertyChanged
{
    private int _count;
    public string IconKey { get; set; } = "";
    [JsonIgnore] public IconDefinition? Presentation { get; set; }
    [JsonIgnore] public BitmapSource? Icon => Presentation?.Icon;
    [JsonIgnore] public string IconFallback => string.IsNullOrEmpty(Name) ? "?" : Name[..1];
    // 符文用品质代替等级；等级为 0 的物品不显示角标。
    [JsonIgnore] public string QualityLabel => string.IsNullOrWhiteSpace(QualityName) ? $"品级 {Quality}" : QualityName;
    [JsonIgnore] public string LevelLabel => Type == 3 ? QualityLabel : Level > 0 ? $"Lv.{Level}" : "";
    [JsonIgnore] public string Tooltip => $"{Name} · ID {Id}\n{ContainerName} · 槽位 {FieldIndex}\n{QualityLabel}{(Level > 0 ? $" · 等级 {Level}" : "")} · 数量 {Count}\n{Presentation?.IconWarning}";
    public int Container { get; set; }
    public string ContainerName { get; set; } = "";
    public int FieldIndex { get; set; }
    public int Type { get; set; }
    public string TypeName { get; set; } = "";
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Quality { get; set; }
    public string QualityName { get; set; } = "";
    public int Level { get; set; }
    public int Count
    {
        get => _count;
        set
        {
            if (_count == value) return;
            _count = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Count)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Tooltip)));
        }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class InventoryAddEdit
{
    public int Type { get; set; }
    public int Id { get; set; }
    public int Quality { get; set; }
    public int Level { get; set; }
    public int Count { get; set; }
}

public sealed class RuleOption
{
    public int Value { get; set; }
    public string Name { get; set; } = "";
    public string Display => $"{Value} · {Name}";
}

public sealed class EquipmentTemplate
{
    public string IconKey { get; set; } = "";
    public string Description { get; set; } = "";
    [JsonIgnore] public IconDefinition? Presentation { get; set; }
    [JsonIgnore] public BitmapSource? Icon => Presentation?.Icon;
    [JsonIgnore] public string IconFallback => string.IsNullOrEmpty(Name) ? "?" : Name[..1];
    [JsonIgnore] public string LevelLabel => PartName;
    [JsonIgnore] public string NameSuffix => "";
    [JsonIgnore] public string Tooltip => $"{Display}\n{(SetId > 0 ? $"{JobName} · {SetName}\n" : "")}{Description}\n{Presentation?.IconWarning}";
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Part { get; set; }
    public string PartName { get; set; } = "";
    public int BaseQuality { get; set; }
    public int JobId { get; set; }
    public string JobName { get; set; } = "";
    public int SetId { get; set; }
    public string SetName { get; set; } = "";
    public List<int> AllowedQualities { get; set; } = new();
    public string Display => $"{Id} · {Name}  /  {PartName}";
}

public sealed class EquipmentEdit
{
    public int TemplateId { get; set; }
    public int Quality { get; set; }
    public int Level { get; set; }
    public int ForgeLevel { get; set; }
    public int? SocketCount { get; set; }
    public List<int?>? SocketTypes { get; set; }
    public List<AffixEdit> Affixes { get; set; } = new();
}

public sealed class EquipmentRules
{
    public int MaximumAffixCount { get; set; }
    public int MaximumAffixLevel { get; set; }
    public List<int> AllowedForgeLevels { get; set; } = new();
    public int SocketLevelRequirement { get; set; }
    public bool CanAddSockets { get; set; }
    public List<int> AllowedSocketCounts { get; set; } = new();
    public List<RuleOption> AllowedSocketTypes { get; set; } = new();
    public Dictionary<int, int> AffixQualityLimits { get; set; } = new();
    public Dictionary<int, string> AffixQualityNames { get; set; } = new();
    public List<AffixOption> AllowedAffixes { get; set; } = new();
    public List<AffixEdit> GeneratedAffixes { get; set; } = new();
    // 仅“角色身上装备”返回：该装备的当前等级 / 锻造等级与可选等级。
}

public sealed class EquipmentSocketEdit
{
    public string Name { get; set; } = "";
    public List<RuleOption> Options { get; set; } = new();
    public int SelectedType { get; set; } = -1;
}

internal static class AffixPresentation
{
    internal static string CleanName(string name) => Regex.Replace(name, @"\{\d+\}%?", "").Trim();
}

public sealed class AffixOption
{
    public int Id { get; set; }
    public int Quality { get; set; }
    public string QualityName { get; set; } = "";
    public string Name { get; set; } = "";
    [JsonIgnore] public string DisplayName => AffixPresentation.CleanName(Name);
    public List<AffixValueRange> ValueRanges { get; set; } = new();
    public string Display => $"{Id} · {Name}";
}

public sealed class AffixEdit : INotifyPropertyChanged
{
    private int _level;
    private int? _value;
    public int Id { get; set; }
    public int Quality { get; set; }
    public string QualityName { get; set; } = "";
    public string Name { get; set; } = "";
    // 固定特殊词条在表格里直接标注，避免用户误以为可以替换。
    [JsonIgnore] public string DisplayName => AffixPresentation.CleanName(Name);
    public int Level
    {
        get => _level;
        set
        {
            if (_level == value) return;
            _level = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Level)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ValueRange)));
            var range = ValueRanges.FirstOrDefault(item => item.Level == value);
            if (range != null)
                Value = range.Maximum;
        }
    }
    public int? Value
    {
        get => _value;
        set
        {
            if (_value == value) return;
            _value = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ValueText)));
        }
    }
    // 数值输入框绑定此属性：留空表示 null（由游戏原生随机），其余必须为当前等级范围内的整数。
    [JsonIgnore]
    public string ValueText
    {
        get => _value?.ToString(CultureInfo.InvariantCulture) ?? "";
        set
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                Value = null;
                return;
            }
            if (!int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                throw new FormatException("请输入整数，或留空由游戏随机。");
            var range = ValueRanges.FirstOrDefault(item => item.Level == Level);
            if (range == null)
                throw new InvalidOperationException("该词条没有可用的数值范围，使用游戏原生随机。");
            if (parsed < range.Minimum || parsed > range.Maximum)
                throw new ArgumentException($"数值需在 {range.Minimum}-{range.Maximum} 之间。");
            Value = parsed;
        }
    }
    private bool _hasReplacementCandidates = true;
    // 当前行是否还有可替换的其他词条；没有时禁用替换下拉框。
    [JsonIgnore]
    public bool HasReplacementCandidates
    {
        get => _hasReplacementCandidates;
        set
        {
            if (_hasReplacementCandidates == value) return;
            _hasReplacementCandidates = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasReplacementCandidates)));
        }
    }
    public List<AffixValueRange> ValueRanges { get; set; } = new();
    public string ValueRange
    {
        get
        {
            var range = ValueRanges.FirstOrDefault(item => item.Level == Level);
            return range == null ? "游戏特殊随机/未提供" : $"{range.Minimum}-{range.Maximum}";
        }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class AffixValueRange
{
    public int Level { get; set; }
    public int Minimum { get; set; }
    public int Maximum { get; set; }
}


public sealed class HeroEdit
{
    private static readonly string[] RomanNumerals =
        { "", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X" };

    public int UniqueId { get; set; }
    public string Name { get; set; } = "";
    public string IconKey { get; set; } = "";
    [JsonIgnore] public IconDefinition? Presentation { get; set; }
    [JsonIgnore] public BitmapSource? Icon => Presentation?.Icon;
    [JsonIgnore] public string IconFallback => string.IsNullOrEmpty(Name) ? "?" : Name[..1];
    public string JobName { get; set; } = "";
    // 冒险编队序号，游戏中以罗马数字显示在角色头像右上角。
    public int AdventureIndex { get; set; }
    public bool IsAdventureBusy { get; set; }
    [JsonIgnore] public string LevelLabel => $"等级：{Level}";
    [JsonIgnore] public string AdventureLabel =>
        AdventureIndex > 0 && AdventureIndex < RomanNumerals.Length ? RomanNumerals[AdventureIndex] : "";
    [JsonIgnore] public string BusyMark => IsAdventureBusy ? "✕" : "";
    [JsonIgnore]
    public string Tooltip =>
        $"{Name}{(string.IsNullOrWhiteSpace(JobName) ? "" : $" · {JobName}")}\n" +
        $"等级 {Level} / 上限 {MaximumLevel} · 品级 {Quality} · 赐福 {BlessingLevel}\n" +
        $"角色 ID {UniqueId}{(string.IsNullOrWhiteSpace(AdventureLabel) ? "" : $" · 编队 {AdventureLabel}")}" +
        (IsAdventureBusy ? "\n正在冒险：返回城镇后才能修改" : "") +
        $"\n{Presentation?.IconWarning}";
    public int Level { get; set; }
    public int MaximumLevel { get; set; }
    public int BlessingLevel { get; set; }
    public int Quality { get; set; }
    public float Strength { get; set; }
    public float Dexterity { get; set; }
    public float Intelligence { get; set; }
    public int RemainingSkillPoints { get; set; }
    public int MaximumAlienSkills { get; set; }
    public int AlienSkillCount { get; set; }
    public int MaximumInspiredTalents { get; set; }
    public int InspiredTalentCount { get; set; }
    public List<GrowthAttributeEdit> GrowthAttributes { get; set; } = new();
    public List<TalentSlotEdit> TalentSlots { get; set; } = new();
    public string Display => $"{Name}  ·  ID {UniqueId}";
}

public sealed class GrowthAttributeEdit
{
    public int Type { get; set; }
    public string Name { get; set; } = "";
    public float Value { get; set; }
    public int MinimumValue { get; set; }
    public int MaximumValue { get; set; }
    public string ValueRange => $"{MinimumValue}-{MaximumValue}";
}

public sealed class TalentSlotEdit : INotifyPropertyChanged
{
    private int _talentId;
    private int _skillId;
    private string _name = "";
    private int _level;
    private int _minimumLevel;
    private int _maximumLevel;
    private List<SkillOption> _skillOptions = new();
    private bool _isSelected;

    public int TreeRow { get; set; }
    public int TreeColumn { get; set; }
    public int RequiredHeroLevel { get; set; }
    public bool IsLocked { get; set; }
    public int SlotId { get; set; }
    public bool IsAlien { get; set; }
    public bool IsInspired { get; set; }
    public bool CanChangeTalent { get; set; }
    public int TalentId
    {
        get => _talentId;
        set => SetField(ref _talentId, value);
    }
    public int SkillId
    {
        get => _skillId;
        set => SetField(ref _skillId, value);
    }
    public string Kind { get; set; } = "";
    public string Category { get; set; } = "";
    public int CategoryOrder { get; set; }
    public string Name
    {
        get => _name;
        set => SetField(ref _name, value);
    }
    public int Level
    {
        get => _level;
        set => SetField(ref _level, value);
    }
    public int MinimumLevel
    {
        get => _minimumLevel;
        set
        {
            if (SetField(ref _minimumLevel, value))
                OnPropertyChanged(nameof(LevelRange));
        }
    }
    public int MaximumLevel
    {
        get => _maximumLevel;
        set
        {
            if (SetField(ref _maximumLevel, value))
                OnPropertyChanged(nameof(LevelRange));
        }
    }
    public List<SkillOption> SkillOptions
    {
        get => _skillOptions;
        set => SetField(ref _skillOptions, value);
    }
    public string LevelRange => $"{MinimumLevel} - {MaximumLevel}";
    [JsonIgnore]
    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }
    [JsonIgnore]
    public SkillOption? CurrentOption => SkillOptions.FirstOrDefault(option => option.TalentId == TalentId);
    [JsonIgnore]
    public BitmapSource? Icon => CurrentOption?.Presentation?.Icon;
    [JsonIgnore]
    public string IconFallback => string.IsNullOrEmpty(Name) ? "?" : Name[..1];
    [JsonIgnore]
    public string LevelLabel => $"{Level}/{MaximumLevel}";
    [JsonIgnore]
    public bool IsLearned => Level > 0;
    [JsonIgnore]
    public string Tooltip => $"{Name}\n{Kind} · 位置 {SlotId}\n角色需求 {RequiredHeroLevel} 级 · 合法等级 {LevelRange}\n" +
        (IsLocked ? "当前角色尚未解锁此节点；提交时仍按游戏规则校验。\n" : "") +
        $"当前编辑等级 {Level}\n\n图鉴基础说明（实际数值以游戏为准）：\n{CurrentOption?.Presentation?.Description}\n{CurrentOption?.Presentation?.IconWarning}";

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnPropertyChanged(propertyName);
        if (propertyName is nameof(TalentId) or nameof(SkillOptions))
        {
            OnPropertyChanged(nameof(CurrentOption));
            OnPropertyChanged(nameof(Icon));
        }
        OnPropertyChanged(nameof(IconFallback));
        OnPropertyChanged(nameof(LevelLabel));
        OnPropertyChanged(nameof(IsLearned));
        OnPropertyChanged(nameof(Tooltip));
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public sealed class SkillOption
{
    public int TalentId { get; set; }
    public int SkillId { get; set; }
    public string Name { get; set; } = "";
    public string JobName { get; set; } = "";
    public int MaximumLevel { get; set; }
    public bool IsCurrentOnly { get; set; }
    [JsonIgnore]
    public TalentDefinition? Presentation { get; set; }
    [JsonIgnore]
    public BitmapSource? Icon => Presentation?.Icon;
    [JsonIgnore]
    public string IconFallback => string.IsNullOrEmpty(Name) ? "?" : Name[..1];
    [JsonIgnore]
    public string LevelLabel => $"上限 {MaximumLevel}";
    [JsonIgnore]
    public string Tooltip => $"{Display}\n\n图鉴基础说明（实际数值以游戏为准）：\n{Presentation?.Description}\n{Presentation?.IconWarning}";
    public string Display => (string.IsNullOrWhiteSpace(JobName)
        ? $"{Name}  ·  上限 {MaximumLevel}"
        : $"{Name}  ·  {JobName}  ·  上限 {MaximumLevel}") + (IsCurrentOnly ? "  ·  当前存档（仅保留）" : "");
}

public class IconDefinition
{
    public string IconKey { get; set; } = "";
    public string IconBase64 { get; set; } = "";
    public string IconWarning { get; set; } = "";
    [JsonIgnore]
    public BitmapSource? Icon { get; private set; }

    internal void LoadIcon()
    {
        if (Icon != null || string.IsNullOrEmpty(IconBase64))
            return;
        using var stream = new System.IO.MemoryStream(Convert.FromBase64String(IconBase64));
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        Icon = bitmap;
    }

}

public sealed class TalentDefinition : IconDefinition
{
    public string Description { get; set; } = "";
}

public sealed class CurrencyEdit
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string IconKey { get; set; } = "";
    public int Count { get; set; }
    public int MaximumCount { get; set; }
    [JsonIgnore] public IconDefinition? Presentation { get; set; }
    [JsonIgnore] public BitmapSource? Icon => Presentation?.Icon;
    [JsonIgnore] public string Tooltip => $"{Name}\n" +
        (MaximumCount > 0 ? $"当前游戏容量上限：{MaximumCount}" : "当前游戏未设置容量上限。") +
        $"\n{Presentation?.IconWarning}";
}
