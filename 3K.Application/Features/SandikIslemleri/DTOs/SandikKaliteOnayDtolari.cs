namespace _3K.Application.Features.SandikIslemleri.DTOs
{
    /// <summary>
    /// Tekil/toplu kalite onayının sonucu: bu istekle onaylanan ve zaten geçerli onayı olduğu için atlanan sandık sayısı.
    /// </summary>
    public sealed class SandikKaliteOnaySonucDto
    {
        public int OnaylananSayisi { get; init; }
        public int ZatenOnayliSayisi { get; init; }
    }
}
