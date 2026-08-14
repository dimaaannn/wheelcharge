using System.Collections.Generic;

namespace WheelCharge.Protocol
{
    /// <summary>Один собранный кадр: код команды/ответа, тело и признак битой контрольной суммы.</summary>
    internal readonly struct HwscFrame
    {
        public byte Cmd { get; }
        public byte[] Payload { get; }
        public bool BadChecksum { get; }

        public HwscFrame(byte cmd, byte[] payload, bool badChecksum)
        {
            Cmd = cmd; Payload = payload; BadChecksum = badChecksum;
        }
    }

    /// <summary>
    /// Накопительная сборка кадров из потокового BLE-приёма. Держит буфер внутри —
    /// каждый вызов <see cref="Feed"/> дописывает пришедшие байты и возвращает все кадры,
    /// которые к этому моменту собрались целиком (возможно — ни одного, возможно — несколько).
    /// Кодек кадра — <see cref="FrameCodec"/>, формат — docs/PROTOCOL.md §2. Не потокобезопасен:
    /// вызывающий синхронизирует доступ сам, если байты приходят из нескольких потоков.
    /// </summary>
    internal sealed class FrameAssembler
    {
        private readonly List<byte> _buffer = new();

        /// <summary>Дописывает входящие байты и возвращает все кадры, собранные к этому моменту.</summary>
        public IReadOnlyList<HwscFrame> Feed(byte[] bytes)
        {
            _buffer.AddRange(bytes);
            var frames = new List<HwscFrame>();
            while (FrameCodec.TryParse(_buffer, out var cmd, out var payload, out var bad))
                frames.Add(new HwscFrame(cmd, payload, bad));
            return frames;
        }

        /// <summary>
        /// Забыть недособранный хвост. Звать при обрыве связи и перед новым подключением:
        /// оборванный на середине кадр иначе доживает в буфере до следующего сеанса и
        /// приклеивается к началу первого нового кадра. Это не падение, а тихая порча
        /// нескольких кадров, пока поток не досинхронизируется сам по контрольной сумме, —
        /// то есть беда, которую потом ищут неделю.
        /// </summary>
        public void Reset() => _buffer.Clear();
    }
}
