using WheelCharge.App.Collections;
using Xunit;

namespace WheelCharge.App.Tests;

/// <summary>
/// Кольцевой буфер точек графика — приём из `WheelTalk.Core/Logging/CircularBuffer.cs`
/// (Add/Snapshot/Clear/Count), своя простая реализация (см. `RingBuffer.cs` — почему без
/// lock-free и без требования "ёмкость степенью двойки").
/// </summary>
public class RingBufferTests
{
    [Fact]
    public void Ctor_NonPositiveCapacity_Throws()
    {
        Assert.Throws<System.ArgumentOutOfRangeException>(() => new RingBuffer<int>(0));
        Assert.Throws<System.ArgumentOutOfRangeException>(() => new RingBuffer<int>(-1));
    }

    [Fact]
    public void Ctor_NotPowerOfTwo_IsAllowed()
    {
        // Ёмкость по ТЗ — 48 точек, не степень двойки; в отличие от образца это не проблема.
        var buffer = new RingBuffer<int>(48);
        Assert.Equal(48, buffer.Capacity);
    }

    [Fact]
    public void Empty_CountIsZero_SnapshotIsEmpty()
    {
        var buffer = new RingBuffer<int>(4);

        Assert.Equal(0, buffer.Count);
        Assert.Empty(buffer.Snapshot());
    }

    [Fact]
    public void Add_FewerThanCapacity_SnapshotIsInOrder()
    {
        var buffer = new RingBuffer<int>(5);
        buffer.Add(1);
        buffer.Add(2);
        buffer.Add(3);

        Assert.Equal(3, buffer.Count);
        Assert.Equal(new[] { 1, 2, 3 }, buffer.Snapshot());
    }

    [Fact]
    public void Add_ExactlyCapacity_SnapshotIsFullInOrder()
    {
        var buffer = new RingBuffer<int>(3);
        buffer.Add(1);
        buffer.Add(2);
        buffer.Add(3);

        Assert.Equal(3, buffer.Count);
        Assert.Equal(new[] { 1, 2, 3 }, buffer.Snapshot());
    }

    [Fact]
    public void Add_PastCapacity_DropsOldest_KeepsCountAtCapacity()
    {
        var buffer = new RingBuffer<int>(3);
        for (int i = 1; i <= 5; i++) buffer.Add(i);   // 1,2,3,4,5 — окно держит последние 3

        Assert.Equal(3, buffer.Count);
        Assert.Equal(new[] { 3, 4, 5 }, buffer.Snapshot());
    }

    [Fact]
    public void Add_ManyWrapsAround_StillOldestToNewest()
    {
        // Несколько полных оборотов кольца — индекс записи должен корректно обёртываться
        // произвольное число раз, не только один.
        var buffer = new RingBuffer<int>(4);
        for (int i = 1; i <= 17; i++) buffer.Add(i);   // 17 добавлений в кольцо на 4

        Assert.Equal(4, buffer.Count);
        Assert.Equal(new[] { 14, 15, 16, 17 }, buffer.Snapshot());
    }

    [Fact]
    public void Snapshot_CalledTwice_DoesNotMutateOrDrain()
    {
        var buffer = new RingBuffer<int>(3);
        buffer.Add(1);
        buffer.Add(2);

        var first = buffer.Snapshot();
        var second = buffer.Snapshot();

        Assert.Equal(first, second);
        Assert.Equal(2, buffer.Count);
    }

    [Fact]
    public void Clear_ResetsCountAndSnapshot()
    {
        var buffer = new RingBuffer<int>(3);
        buffer.Add(1);
        buffer.Add(2);

        buffer.Clear();

        Assert.Equal(0, buffer.Count);
        Assert.Empty(buffer.Snapshot());
    }

    [Fact]
    public void Clear_ThenAdd_BehavesLikeFreshBuffer()
    {
        var buffer = new RingBuffer<int>(3);
        buffer.Add(1);
        buffer.Add(2);
        buffer.Add(3);
        buffer.Add(4);   // уже был один оборот

        buffer.Clear();
        buffer.Add(9);

        Assert.Equal(new[] { 9 }, buffer.Snapshot());
    }

    [Fact]
    public void RealSpecCapacity_FortyEightPoints_WindowBehavesCorrectly()
    {
        // Реальное число из ТЗ: одна точка на успешный опрос, окно ≈48 c.
        var buffer = new RingBuffer<ChargePointStub>(48);
        for (int i = 0; i < 60; i++)
            buffer.Add(new ChargePointStub(i));

        var snapshot = buffer.Snapshot();
        Assert.Equal(48, snapshot.Length);
        Assert.Equal(12, snapshot[0].Index);    // старейшая оставшаяся — 60-48=12
        Assert.Equal(59, snapshot[^1].Index);   // самая новая
    }

    private readonly record struct ChargePointStub(int Index);
}
