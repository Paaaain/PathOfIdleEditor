using System.Collections;
using System.Globalization;

namespace PathOfIdleEditor.App;

public sealed record AffixValueOption(int? Value)
{
    public string Display => Value?.ToString(CultureInfo.InvariantCulture) ?? "随机";
}

public sealed class AffixValueOptions : IList
{
    private readonly int _minimum;

    public AffixValueOptions() => Count = 1;

    public AffixValueOptions(int minimum, int maximum)
    {
        var count = (long)maximum - minimum + 2;
        if (maximum < minimum || count > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(maximum), "词条数值范围无效或超出下拉列表支持的数量，请刷新游戏规则。");
        _minimum = minimum;
        Count = (int)count;
    }

    public int Count { get; }
    public bool IsReadOnly => true;
    public bool IsFixedSize => true;
    public bool IsSynchronized => false;
    public object SyncRoot => this;

    public AffixValueOption this[int index]
    {
        get
        {
            if (index < 0 || index >= Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            return new AffixValueOption(index == 0 ? null : (int)((long)_minimum + index - 1));
        }
    }

    object? IList.this[int index]
    {
        get => this[index];
        set => throw new NotSupportedException();
    }

    public int IndexOf(object? value)
    {
        if (value is not AffixValueOption option)
            return -1;
        if (option.Value == null)
            return 0;
        var index = (long)option.Value.Value - _minimum + 1;
        return index > 0 && index < Count ? (int)index : -1;
    }

    public bool Contains(object? value) => IndexOf(value) >= 0;

    public IEnumerator GetEnumerator()
    {
        for (var index = 0; index < Count; index++)
            yield return this[index];
    }

    public void CopyTo(Array array, int index)
    {
        for (var offset = 0; offset < Count; offset++)
            array.SetValue(this[offset], index + offset);
    }

    public int Add(object? value) => throw new NotSupportedException();
    public void Clear() => throw new NotSupportedException();
    public void Insert(int index, object? value) => throw new NotSupportedException();
    public void Remove(object? value) => throw new NotSupportedException();
    public void RemoveAt(int index) => throw new NotSupportedException();
}
