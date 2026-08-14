using System;

namespace WheelCharge.App.Collections
{
    /// <summary>
    /// Кольцо фиксированной ёмкости: последние <see cref="Capacity"/> добавленных элементов,
    /// от старого к новому. Приём — по образцу <c>WheelTalk.Core/Logging/CircularBuffer.cs</c>
    /// (тот же набор операций: <see cref="Add"/>/<see cref="Snapshot"/>/<see cref="Clear"/>),
    /// но не ссылка на тот проект — разные репозитории (слово владельца), и сама реализация
    /// сознательно проще.
    /// </summary>
    /// <remarks>
    /// Образец там — без блокировок, счётчиком с <c>Interlocked</c>: он писался под кадры BLE
    /// (колбэк notify, нельзя блокироваться) и под ёмкость степенью двойки (маска вместо
    /// деления). Здесь пишущая сторона — опрос телеметрии раз в секунду, не кадр в кадр, и
    /// ёмкость по ТЗ — 48 точек, не степень двойки. Обычный <see langword="lock"/> вокруг
    /// массива и указателя проще, ничем не жертвует на такой частоте записи и не требует
    /// подгонять число 48 под маску. Усложнять до lock-free — не тот случай ("мера").
    /// </remarks>
    public interface IRingBuffer<T>
    {
        int Capacity { get; }

        /// <summary>Сколько ячеек реально хранят записанное — <c>min(всего добавлено, Capacity)</c>.</summary>
        int Count { get; }

        void Add(T item);

        /// <summary>Забывает всё добавленное.</summary>
        void Clear();

        /// <summary>Копия текущего содержимого, от старого к новому. Ничего не снимает и не
        /// помечает — те же элементы остаются на месте для следующего вызова.</summary>
        T[] Snapshot();
    }

    /// <inheritdoc cref="IRingBuffer{T}"/>
    public sealed class RingBuffer<T> : IRingBuffer<T>
    {
        private readonly T[] _items;
        private readonly object _gate = new();
        private int _writeIndex;
        private int _count;

        public RingBuffer(int capacity)
        {
            if (capacity <= 0)
                throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "Ёмкость кольца должна быть положительной.");

            _items = new T[capacity];
        }

        public int Capacity => _items.Length;

        public int Count { get { lock (_gate) return _count; } }

        public void Add(T item)
        {
            lock (_gate)
            {
                _items[_writeIndex] = item;
                _writeIndex = (_writeIndex + 1) % _items.Length;
                if (_count < _items.Length) _count++;
            }
        }

        public void Clear()
        {
            lock (_gate)
            {
                Array.Clear(_items);
                _writeIndex = 0;
                _count = 0;
            }
        }

        public T[] Snapshot()
        {
            lock (_gate)
            {
                var result = new T[_count];
                // Кольцо ещё не заполнилось целиком (_count < Capacity) — писали с индекса 0,
                // старейшее лежит в начале массива, копировать со сдвигом не нужно.
                int oldestIndex = _count < _items.Length ? 0 : _writeIndex;
                for (int i = 0; i < _count; i++)
                    result[i] = _items[(oldestIndex + i) % _items.Length];
                return result;
            }
        }
    }
}
