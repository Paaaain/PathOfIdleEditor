using System.Windows;
using System.Windows.Controls;

namespace PathOfIdleEditor.App;

public partial class MainWindow
{
    private TalentSlotEdit? _selectedTalentSlot;

    private void BindTalentTree(HeroEdit? hero)
    {
        SelectTalentNode(null);
        var rows = new List<TalentTreeRow>();
        if (hero != null)
        {
            foreach (var category in new[] { "启迪天赋", "异化技能" })
            {
                var extras = hero.TalentSlots.Where(slot => slot.Category == category).ToList();
                if (extras.Count > 0)
                    rows.Add(new TalentTreeRow(category, extras));
            }
            rows.AddRange(hero.TalentSlots
                .Where(slot => slot.Category is "天赋技能" or "天赋专精")
                .GroupBy(slot => (slot.TreeRow, slot.RequiredHeroLevel))
                .OrderByDescending(group => group.Key.RequiredHeroLevel)
                .ThenByDescending(group => group.Key.TreeRow)
                .Select(group => new TalentTreeRow(
                    group.Key.RequiredHeroLevel > 0 ? $"{group.Key.RequiredHeroLevel} 级" : "天赋",
                    group.OrderBy(slot => slot.Category == "天赋技能" ? 0 : 1)
                        .ThenBy(slot => slot.TreeColumn).ThenBy(slot => slot.SlotId).ToList())));
            var basic = hero.TalentSlots.Where(slot => slot.Category == "基础技能").ToList();
            if (basic.Count > 0)
                rows.Add(new TalentTreeRow("基础技能", basic));
        }
        TalentRows.ItemsSource = rows;
        TalentTreeEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SelectTalentNode(TalentSlotEdit? slot)
    {
        if (_selectedTalentSlot != null)
            _selectedTalentSlot.IsSelected = false;
        _selectedTalentSlot = slot;
        if (slot != null)
            slot.IsSelected = true;
        TalentDetails.DataContext = slot;
        TalentDetails.ScrollToTop();
        TalentDetails.Visibility = slot == null ? Visibility.Collapsed : Visibility.Visible;
        TalentEditorPanel.Visibility = slot == null ? Visibility.Collapsed : Visibility.Visible;
        if (slot != null)
            TalentEditorPanel.IsExpanded = true;
        TalentSelectionHint.Visibility = slot == null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TalentNode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: TalentSlotEdit slot })
            return;
        if (HasValidationError(TalentDetails))
        {
            SetStatus("请先将当前节点的技能等级改为整数。", false);
            return;
        }
        SelectTalentNode(slot);
    }

    private void TalentChoice_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedTalentSlot is not { } slot ||
            sender is not Button { DataContext: SkillOption option })
            return;
        if (HasValidationError(TalentDetails))
        {
            SetStatus("请先将当前节点的技能等级改为整数。", false);
            return;
        }
        if (!slot.CanChangeTalent || !slot.SkillOptions.Contains(option) ||
            option.MaximumLevel < slot.MinimumLevel)
        {
            SetStatus("该技能不能用于当前节点，请刷新游戏数据后重试。", false);
            return;
        }
        slot.TalentId = option.TalentId;
        slot.SkillId = option.SkillId;
        slot.Name = option.Name;
        slot.MaximumLevel = option.MaximumLevel;
        slot.Level = Math.Clamp(slot.Level, slot.MinimumLevel, slot.MaximumLevel);
        if (HeroCombo.SelectedItem is HeroEdit hero && slot.Category == "天赋技能")
            RefreshTalentSkillOptions(hero);
        SetStatus($"位置 {slot.SlotId} 已选择“{option.Name}”；点击底部应用后写入游戏。", true);
    }

    private void TalentLevelStep_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedTalentSlot is not { } slot || sender is not Button { Tag: string direction })
            return;
        if (HasValidationError(TalentDetails))
        {
            SetStatus("技能等级只能填写整数。", false);
            return;
        }
        var step = direction == "decrease" ? -1 : 1;
        slot.Level = (int)Math.Clamp((long)slot.Level + step, slot.MinimumLevel, slot.MaximumLevel);
    }
}

internal sealed record TalentTreeRow(string Title, List<TalentSlotEdit> Nodes);
