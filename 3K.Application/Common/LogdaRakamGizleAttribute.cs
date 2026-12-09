namespace _3K.Application.Common;

/// <summary>
/// İstek alanının değeri hata loguna yazılırken bütün rakamları gizlenir (<c>Behaviors.IstekGirdisi</c>). Kişisel
/// numaranın (ör. TC kimlik numarası) tamamının ya da bir kısmının yazılabildiği serbest metin alanlarında kullanılır;
/// harfler görünür kalır, böylece satır hata ayıklamaya yine yarar. Alanı doğrulamaz ve yanıtı değiştirmez.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class LogdaRakamGizleAttribute : Attribute;
