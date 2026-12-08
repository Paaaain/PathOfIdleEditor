using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace PathOfIdleEditor.App;

public partial class MainWindow
{
    private static IconDefinition ResolveIcon(Dictionary<string, IconDefinition> icons, string key)
    {
        var icon = icons.GetValueOrDefault(key)
            ?? new IconDefinition { IconWarning = "桥接未提供该图标，请更新桥接 DLL 并重启游戏。" };
        icon.LoadIcon();
        return icon;
    }

    private async void ApplyCurrency_Click(object sender, RoutedEventArgs e)
    {
        await RunAsync(async () =>
        {
            if (sender is not Button { DataContext: CurrencyEdit currency })
                throw new InvalidOperationException("请选择需要修改的资源。");
            if (HasValidationError(CurrencyItems))
                throw new InvalidOperationException("资源数量只能填写大于等于 0 的整数。");
            if (currency.Count < 0)
                throw new InvalidOperationException("资源数量不能小于 0。");
            var response = await BridgeClient.SendAsync(new EditorRequest { Action = "updateCurrency", Currency = currency });
            EnsureSuccess(response);
            BindInventory(response.Inventory ?? throw new InvalidDataException("桥接没有返回更新后的资源和背包。"));
            return response.Message;
        });
    }

    private void LordJobLevelText_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox text || LordJobsGrid.SelectedItem is not LordJobEdit job)
            return;
        if (!int.TryParse(text.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var level))
            return;
        job.Level = level;
        SyncLordJobRule(job);
        RefreshLordJobDetails(job);
    }

    private void InventoryGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loadingControls && InventoryItemEditor.DataContext is InventoryItemEdit previous &&
            !ReferenceEquals(previous, InventoryGrid.SelectedItem) && InventoryGrid.Items.Contains(previous) &&
            HasValidationError(InventoryItemEditor))
        {
            InventoryGrid.SelectedItem = previous;
            SetStatus("请先将当前堆叠的数量改为整数。", false);
            return;
        }
        InventoryItemEditor.DataContext = InventoryGrid.SelectedItem;
    }

    private void RefreshLordJobDetails(LordJobEdit job)
    {
        LordCurrentAttributes.Text = $"力量 +{job.Strength}    敏捷 +{job.Dexterity}    智力 +{job.Intelligence}";
        var next = job.AttributeRules.FirstOrDefault(item => item.Level == job.Level + 1);
        LordNextAttributes.Text = next == null
            ? "当前等级没有下一等级的成长规则。"
            : $"下一等级累计：力量 +{next.StrengthMinimum}    敏捷 +{next.DexterityMinimum}    智力 +{next.IntelligenceMinimum}";
        var rules = _snapshot?.Lord.JobLevelRules;
        var rule = rules?.FirstOrDefault(item => item.Level == job.Level);
        LordCurrentTalentPoints.Text = "天赋点数：未提供";
        LordCurrentMasteryCap.Text = "精通等级上限：未提供";
        LordNextTalentBonuses.Text = "";
        if (rules == null || rule == null)
        {
            LordTalentRuleText.Text = "该魔偶等级不存在于当前游戏规则中。";
            return;
        }
        if (rule.TalentPoints is not int points || rule.MasteryLevelCap is not int cap)
        {
            LordTalentRuleText.Text = "桥接未提供天赋点数和精通等级上限，请更新桥接 DLL 并重启游戏。";
            return;
        }
        LordCurrentTalentPoints.Text = $"天赋点数 +{points}";
        LordCurrentMasteryCap.Text = $"精通等级上限 +{cap}";
        LordTalentRuleText.Text = $"所有{job.JobName}获得上述加成。魔偶 {job.Level} 级要求崇拜者至少 {job.RequiredLordLevel} 级；天赋点数与精通等级上限只读，由游戏按等级计算。";
        var futureRules = rules.Where(item => item.Level > job.Level).OrderBy(item => item.Level).ToList();
        var nextPoints = futureRules.FirstOrDefault(item => item.TalentPoints > points);
        var nextCap = futureRules.FirstOrDefault(item => item.MasteryLevelCap > cap);
        LordNextTalentBonuses.Text =
            (nextPoints == null ? "天赋点数：后续无增加" : $"天赋点数 +{nextPoints.TalentPoints - points}（{nextPoints.Level} 级可获得）") + "\n" +
            (nextCap == null ? "精通等级上限：后续无增加" : $"精通等级上限 +{nextCap.MasteryLevelCap - cap}（{nextCap.Level} 级可获得）");
    }
}
