using System.Text.Json;
using MediatR;

namespace _3K.Application.Common;

/// <summary>
/// Onay kuyruğunda saklanan komutun güvenli çözümü: tip yalnız bu derlemedeki onaylı MediatR komutlarından olabilir, gövde
/// aynı JSON ayarlarıyla okunur. Onaylı yürütme (<c>IslemOnaylaCommandHandler</c>) ve görünürlük kapısının karardan önceki
/// denetimi (<see cref="ProjeBaglamCozucu"/>, Y-21) aynı çözümü kullanır; ikisi farklı komut göremez.
/// </summary>
public static class OnayKomutCozucu
{
    /// <summary>Saklanan gövdenin okunma ayarları.</summary>
    public static JsonSerializerOptions GovdeAyarlari { get; } = new()
    {
        PropertyNameCaseInsensitive = true,
        MaxDepth = 64
    };

    /// <summary>
    /// Saklanan tip adını çözer; bu derlemedeki onaylı bir MediatR komutu değilse <c>null</c> (başka derlemenin ya da onaysız
    /// komutun tipi yürütülmez).
    /// </summary>
    public static Type? Tip(string? commandType)
    {
        if (string.IsNullOrWhiteSpace(commandType))
            return null;

        var targetType = Type.GetType(commandType, throwOnError: false, ignoreCase: false);
        if (targetType == null || targetType.IsAbstract || targetType.IsGenericTypeDefinition)
            return null;

        if (targetType.Assembly != typeof(OnayKomutCozucu).Assembly)
            return null;

        var mediatRRequestMi = targetType.GetInterfaces().Any(interfaceType =>
            interfaceType.IsGenericType &&
            interfaceType.GetGenericTypeDefinition() == typeof(IRequest<>));

        var onayliKomutMu = typeof(IApprovalOperation).IsAssignableFrom(targetType) &&
            (typeof(IRequireApproval).IsAssignableFrom(targetType) ||
             typeof(IAlwaysRequireApproval).IsAssignableFrom(targetType) ||
             typeof(IConfigurableApproval).IsAssignableFrom(targetType));

        return mediatRRequestMi && onayliKomutMu ? targetType : null;
    }

    /// <summary>
    /// Saklanan komutu çözer; tip ya da gövde okunamazsa <c>null</c> (hata ayrıntısı döndürmez). Yürütme yolu hataları kendisi
    /// kaydeder; bu yöntem yalnız karardan önceki denetim içindir.
    /// </summary>
    public static object? CozVeyaBos(string? commandType, string? payloadJson)
    {
        var tip = Tip(commandType);
        if (tip == null || string.IsNullOrWhiteSpace(payloadJson))
            return null;

        try
        {
            return JsonSerializer.Deserialize(payloadJson, tip, GovdeAyarlari);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }
}
