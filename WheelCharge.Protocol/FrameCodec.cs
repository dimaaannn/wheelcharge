using System;
using System.Collections.Generic;

namespace WheelCharge.Protocol
{
    /// <summary>
    /// Кодек кадра GULI "HW Smart Charger" (модуль hwcdq). Транспортно-независим.
    /// Кадр: [LEN][CMD][PAYLOAD...][CHK],
    ///   LEN = payload.Length + 2 (число байт после LEN),
    ///   CHK = (CMD + Σpayload) &amp; 0xFF  (LEN в сумму НЕ входит),
    ///   все многобайтовые значения — little-endian.
    /// Подробности и происхождение — docs/PROTOCOL.md.
    /// </summary>
    internal static class FrameCodec
    {
        /// <summary>Контрольная сумма: (CMD + сумма байт payload) по модулю 256.</summary>
        public static byte Checksum(byte cmd, byte[] payload)
        {
            int s = cmd;
            if (payload != null)
                for (int i = 0; i < payload.Length; i++) s += payload[i];
            return (byte)(s & 0xFF);
        }

        /// <summary>Максимум байт полезной нагрузки: LEN = payload+2 должен влезать в один байт (≤255).</summary>
        public const int MaxPayloadLength = 253;

        /// <summary>Собирает полный кадр для отправки.</summary>
        /// <exception cref="ArgumentException">payload длиннее <see cref="MaxPayloadLength"/> — LEN не влезет в байт.</exception>
        public static byte[] Build(byte cmd, byte[]? payload = null)
        {
            payload ??= Array.Empty<byte>();
            if (payload.Length > MaxPayloadLength)
                throw new ArgumentException(
                    $"payload {payload.Length} байт превышает предел {MaxPayloadLength} (LEN = payload+2 не влезает в байт)",
                    nameof(payload));
            int len = payload.Length + 2;                 // CMD + PAYLOAD + CHK
            var f = new byte[1 + len];
            f[0] = (byte)len;
            f[1] = cmd;
            Array.Copy(payload, 0, f, 2, payload.Length);
            f[f.Length - 1] = Checksum(cmd, payload);
            return f;
        }

        /// <summary>
        /// Пытается извлечь первый полный кадр из накопительного буфера.
        /// При успехе снимает байты кадра из <paramref name="buffer"/> и возвращает true.
        /// Если полного кадра ещё нет — возвращает false; мусорные байты длины (LEN &lt; 2 —
        /// в кадре не помещаются CMD и CHK) выбрасываются сразу, и разбор продолжается со
        /// следующего байта: кадр, лежащий за мусором, не должен ждать следующей порции приёма.
        /// Кадр с неверной суммой тоже снимается, но помечается <paramref name="badChecksum"/>=true.
        /// </summary>
        public static bool TryParse(List<byte> buffer, out byte cmd, out byte[] payload, out bool badChecksum)
        {
            cmd = 0;
            payload = Array.Empty<byte>();
            badChecksum = false;
            if (buffer == null) return false;

            while (buffer.Count >= 2)
            {
                int len = buffer[0];
                if (len < 1) { buffer.RemoveAt(0); continue; }              // мусорный байт длины
                if (len < 2) { buffer.RemoveRange(0, 1 + len); continue; }  // LEN=1: нет места под CMD+CHK
                if (buffer.Count < 1 + len) return false;                   // тело ещё не пришло

                cmd = buffer[1];
                int payloadLen = len - 2;                                   // = LEN - CMD - CHK
                payload = new byte[payloadLen];
                for (int i = 0; i < payloadLen; i++) payload[i] = buffer[2 + i];
                byte chk = buffer[1 + len - 1];
                buffer.RemoveRange(0, 1 + len);

                badChecksum = Checksum(cmd, payload) != chk;
                return true;
            }
            return false;
        }

        // --- little-endian примитивы без зависимости от System.Memory ---

        public static float ReadF32LE(byte[] p, int offset)
        {
            if (BitConverter.IsLittleEndian)
                return BitConverter.ToSingle(p, offset);
            var t = new[] { p[offset + 3], p[offset + 2], p[offset + 1], p[offset] };
            return BitConverter.ToSingle(t, 0);
        }

        public static ushort ReadU16LE(byte[] p, int offset)
            => (ushort)(p[offset] | (p[offset + 1] << 8));

        public static byte[] WriteF32LE(float v)
        {
            var b = BitConverter.GetBytes(v);
            if (!BitConverter.IsLittleEndian) Array.Reverse(b);
            return b;
        }

        public static byte[] WriteU16LE(int v)
            => new[] { (byte)(v & 0xFF), (byte)((v >> 8) & 0xFF) };
    }

    /// <summary>
    /// Коды команд и ответов (docs/PROTOCOL.md §3). Закон для всех команд, кроме save_config:
    /// код ответа = 2 × код запроса (fw_ver 1→2, check_pass 2→4, change_pass 3→6, sn 4→8,
    /// config 5→0xA, values 6→0xC). save_config — исключение: ответ эхо-м тот же id.
    /// </summary>
    internal static class Cmd
    {
        /// <summary>Запрос версии ПО. Закон rx=2×tx (см. класс) даёт ответ 0x02 — не путать
        /// с числом 0x02 сами по себе, это разные направления одного и того же байта.</summary>
        public const byte FwVerReq   = 0x01;
        public const byte FwVerResp  = 0x02;
        /// <summary>Проверка пароля. Код запроса совпадает с <see cref="FwVerResp"/> (оба — 0x02,
        /// но это разные направления: один только исходящий, другой только входящий), различаются
        /// непустым телом; отвечает устройство кодом 0x04.</summary>
        public const byte CheckPass  = 0x02;
        public const byte ChangePass = 0x03;

        /// <summary>
        /// Запрос серийника. ⚠ <b>0x07 совпадает с id записи уставки выходного напряжения</b>
        /// (<c>save_config</c>, docs/PROTOCOL.md §3): один и тот же байт наружу означает «дай
        /// серийник» при пустом теле и «запиши напряжение» при непустом. Слать только с пустым
        /// телом и только осознанно; в приложениях лучше не слать вовсе — серийник не нужен для
        /// управления, а цена опечатки — испорченная уставка.
        /// Исправлено 13.08.2026: раньше здесь стояло 0x04 (ответ 0x08) — числа были взяты не из
        /// места вызова (dj_chg/Utils/packetUtil.dart:791–800, 829–840).
        /// </summary>
        public const byte Sn         = 0x07;
        public const byte GetConfig  = 0x05;
        public const byte GetValues  = 0x06;

        /// <summary>Ответ на <see cref="Sn"/>. ⚠ Совпадает с эхом <c>save_config(0x0E)</c> —
        /// калибровки обратной связи по напряжению.</summary>
        public const byte RespSn        = 0x0E;
        public const byte RespConfig    = 0x0A;
        public const byte RespValues    = 0x0C;
        public const byte RespCheckPass = 0x04;
        public const byte RespChangePass = 0x06;

        /// <summary>
        /// id записи save_config для кнопки "Open output"/"Close output" — не поле CONFIG,
        /// источник состояния "включён ли выход" — <c>VALUES.OutputOn</c> (docs/PROTOCOL.md §3,
        /// docs/FIELD-MAP-CONFIG.md табл. 2). ⚠ Совпадает с <see cref="RespValues"/>: наружу этот же
        /// байт с непустым однобайтовым телом значит «переключи выход», входящий кадр с 46
        /// байтами — телеметрия, с одним байтом — эхо этой самой записи (см. <see cref="HwscDecoder"/>).
        /// </summary>
        public const byte OutputOnId = 0x0C;

        /// <summary>
        /// Байт «принято» в ответе живого прибора (`tps_2.0.1`): тело ответа — один байт,
        /// <c>0x01</c> успех, <c>0x00</c> отказ. Верно и для пароля, и для записи уставки
        /// (живой захват 13.08.2026, docs/PROTOCOL.md §9 «Живой захват»).
        /// </summary>
        public const byte OkStatus = 0x01;

        /// <summary>Байт статуса в ответе на save_config / change_pass при успехе — по разбору
        /// родного приложения (<c>payload[1]</c>). Живой прибор отвечает иначе, см.
        /// <see cref="OkStatus"/>; оставлено вторым допустимым признаком.</summary>
        public const byte SaveOkStatus = 0x02;

        /// <summary>Нижняя граница диапазона id-полей save_config (docs/PROTOCOL.md §3).</summary>
        public const byte SaveConfigIdMin = 0x07;
        /// <summary>Верхняя граница диапазона id-полей save_config (docs/PROTOCOL.md §3).</summary>
        public const byte SaveConfigIdMax = 0x30;
    }

    /// <summary>
    /// Сериализация пароля для BT (docs/PROTOCOL.md §9).
    /// check_pass — открытый текст; change_pass — MD5-hex каждого пароля в поле 36 байт.
    /// </summary>
    public static class Password
    {
        /// <summary>MD5 от UTF-8 строки → 32-символьная hex-строка в нижнем регистре.</summary>
        public static string Md5Hex(string s)
        {
            using var md5 = System.Security.Cryptography.MD5.Create();
            var h = md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(s ?? string.Empty));
            var sb = new System.Text.StringBuilder(32);
            foreach (var b in h) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        /// <summary>
        /// Тело check_pass (cmd 0x02): <b>MD5-hex пароля</b> (32 ASCII-байта) + завершающий 0x00.
        /// <para>
        /// Хеширует вызывающая сторона, не команда: сама `check_pass` в родном приложении шлёт
        /// строку-параметр как есть, а экран пароля перед вызовом считает
        /// UTF8 → MD5 → hex — тем же порядком вызовов, что и подтверждённый `change_pass`
        /// (main.dart:3767–3809; packetUtil.dart:637–685).
        /// </para>
        /// <para>
        /// Исправлено 13.08.2026. Раньше слался открытый текст — так было записано в §9, и на
        /// живом приборе это дало кадр `07 02 30 31 30 31 00 c4` («0101») с ответом
        /// `03 02 00 02`, не похожим ни на успех, ни на отказ по нашей таблице: прибор ждал хеш.
        /// </para>
        /// </summary>
        public static byte[] CheckPassPayload(string password)
        {
            // ВЕРХНИЙ регистр — не косметика. Живой прибор (`tps_2.0.1`, 13.08.2026) на семь
            // упаковок одного пароля ответил одинаковым отказом `00` и лишь на верхний регистр —
            // `01`. Строчный hex, записанный в §9, прибор не признаёт.
            var u = System.Text.Encoding.ASCII.GetBytes(Md5Hex(password).ToUpperInvariant());
            var p = new byte[u.Length + 1];
            Array.Copy(u, p, u.Length);   // последний байт остаётся 0x00
            return p;
        }

        /// <summary>Тело change_pass (cmd 0x03): field36(MD5hex(old)) + field36(MD5hex(new)) = 72 байта.</summary>
        public static byte[] ChangePassPayload(string oldPassword, string newPassword)
        {
            var p = new byte[72];
            WriteField36(p, 0, Md5Hex(oldPassword));
            WriteField36(p, 36, Md5Hex(newPassword));
            return p;
        }

        /// <summary>Строка ASCII в фиксированное поле 36 байт (обрезка/дополнение нулями).</summary>
        private static void WriteField36(byte[] dst, int offset, string asciiHex)
        {
            var b = System.Text.Encoding.ASCII.GetBytes(asciiHex);
            int n = Math.Min(b.Length, 36);
            Array.Copy(b, 0, dst, offset, n);   // хвост до 36 уже 0x00
        }
    }

    /// <summary>Хелперы сериализации значения для save_config(id, value).</summary>
    internal static class Payload
    {
        public static byte[] F32(float v) => FrameCodec.WriteF32LE(v);
        public static byte[] U8(int v) => new[] { (byte)(v & 0xFF) };
        public static byte[] U16(int v) => FrameCodec.WriteU16LE(v);
        public static byte[] Utf8(string s) => System.Text.Encoding.UTF8.GetBytes(s);
    }
}
