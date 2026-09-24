using System.Diagnostics.Contracts;
using System.Globalization;

namespace NtStreamer.Rtsp.Messages;

public class PortCouple
{
    /// <summary> Первый порт </summary>
    public int First { get; set; }
    /// <summary> Если порт не задан - 0 </summary>
    public int Second { get; set; }

    /// <summary>Создаёт экземпляр <see cref="PortCouple"/>.</summary>
    public PortCouple()
    { }
    /// <summary>Создаёт экземпляр <see cref="PortCouple"/>.</summary>
    /// <param name="first">Первый порт.</param>
    public PortCouple(int first)
    {
        First = first;
        Second = 0;
    }
    /// <summary>Создаёт экземпляр <see cref="PortCouple"/>.</summary>
    /// <param name="first">Первый порт.</param>
    /// <param name="second">Второй порт.</param>
    public PortCouple(int first, int second)
    {
        First = first;
        Second = second;
    }

    /// <summary> Есть ли второй порт (Second != 0) </summary>
    public bool IsSecondPortPresent => Second != 0;

    /// <summary>Разобрать значения портов из строки "port" или "port-port".</summary>
    /// <param name="stringValue">Строка с портом или парой портов.</param>
    /// <returns>Пара портов.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stringValue"/> равен null.</exception>
    public static PortCouple Parse(string stringValue)
    {
        if (stringValue == null)
            throw new ArgumentNullException(nameof(stringValue));
        Contract.Requires(!string.IsNullOrEmpty(stringValue));

        var values = stringValue.Split('-');

        _ = int.TryParse(values[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int tempValue);
        PortCouple result = new(tempValue);

        tempValue = 0;
        if (values.Length > 1)
        {
            _ = int.TryParse(values[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out tempValue);

            // this check is needed because some Hanwha's nvr returns a 1-1 as interleaved string, resulting in a 1-1 port couple
            // will set up ports as 1-0
            if (tempValue == result.First)
            { tempValue = 0; }
        }

        result.Second = tempValue;

        return result;
    }

    /// <summary>Строковое представление: "first-second" или "first".</summary>
    public override string ToString()
    {
        return IsSecondPortPresent ? FormattableString.Invariant($"{First}-{Second}") : First.ToString(CultureInfo.InvariantCulture);
    }
}