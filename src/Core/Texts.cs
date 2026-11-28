using IvaroVolt.Devices;

namespace IvaroVolt.Core;

public static class Texts
{
    public static string Link(LinkState link) => link switch
    {
        LinkState.Online => "conectado",
        LinkState.Asleep => "en reposo o apagado",
        _ => "sin respuesta",
    };

    /// <summary>Una línea de estado legible, p. ej. "82 % · cargando".</summary>
    public static string Status(DeviceState s)
    {
        if (s.Link == LinkState.Online && s.Percent is int p)
        {
            string value = s.Approximate ? $"≈{p} %" : $"{p} %";
            return s.Charge switch
            {
                ChargeState.Charging => $"{value} · cargando",
                ChargeState.Full => $"{value} · cargado",
                _ => value,
            };
        }

        string last = s.Percent is int lp ? $" · último valor {lp} %" : "";
        return s.Link switch
        {
            // Conectado y cargando, pero sin nivel conocido (p. ej. un mando recién enchufado).
            LinkState.Online when s.Charge == ChargeState.Charging => "Cargando",
            LinkState.Online when s.Charge == ChargeState.Full => "Cargado",
            LinkState.Asleep => $"En reposo o apagado{last}",
            _ when s.Kind == DeviceKind.Headset => $"Sin respuesta (¿cargando o apagado?){last}",
            _ => $"Sin respuesta{last}",
        };
    }

    public static string Tooltip(DeviceState s)
    {
        var text = $"{s.Name}\n{Status(s)}";
        return text.Length <= 127 ? text : text[..127];
    }
}
