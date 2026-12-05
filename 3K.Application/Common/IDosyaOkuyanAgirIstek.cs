namespace _3K.Application.Common;

/// <summary>
/// Yanıtı dosya olmayan ama sunucuda çok sayıda kayıtlı dosya açan istek (ör. proje müdürü geçmiş doldurma uygulaması,
/// Y-20). Dışa aktarım sınırına (<c>DisaAktarimHizSiniriBehavior</c>) dosya uçlarıyla aynı kullanıcı kotasından tabidir;
/// böylece ağır okuma art arda tetiklenip sunucuyu meşgul edemez. Yalnız bazı çağrıları ağır olan istek (geçmiş doldurma
/// önizlemesi: önbellekten sayfalama hafif, tarama ağır) işaretlenmez; kotayı handler içinde, tarama öncesinde düşer.
/// </summary>
public interface IDosyaOkuyanAgirIstek { }
