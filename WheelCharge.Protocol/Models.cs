namespace WheelCharge.Protocol
{
    /// <summary>Одно разобранное поле структуры (имя-описание + значение).</summary>
    public readonly struct Field
    {
        public string Name { get; }
        public int Offset { get; }
        public string Type { get; }
        public object Value { get; }

        /// <summary>Единица измерения (В, А, Гц, °C, %, Ач, Втч…) либо пустая строка, где неуместна.</summary>
        public string Unit { get; }

        public Field(string name, int offset, string type, object value, string unit = "")
        {
            Name = name; Offset = offset; Type = type; Value = value; Unit = unit;
        }

        public override string ToString() =>
            Unit.Length == 0 ? $"[{Name}]@{Offset} {Type} = {Value}" : $"[{Name}]@{Offset} {Type} = {Value} {Unit}";
    }
}
