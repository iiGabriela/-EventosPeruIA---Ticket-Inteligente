using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace EventosIAPeru.Core.Shared
{
    /// <summary>
    /// US-16: entiende qué quiere hacer el usuario en el chat sin depender del modelo de IA.
    /// - Reservar: "quiero comprar 3 entradas de ..." → el chat muestra una tarjeta para elegir evento y cantidad.
    /// - Mis reservas: "¿cuáles son mis próximas reservas?" → el chat responde con las compras del propio usuario.
    /// La IA nunca compra: la reserva siempre la confirma el usuario en el formulario de compra.
    /// </summary>
    public static class IntencionChat
    {
        public const int MaximoEntradas = 4;

        public sealed record Resultado(bool QuiereReservar, bool PideMisReservas, int? Cantidad, decimal? PresupuestoSoles);

        private static readonly string[] PalabrasMisReservas =
            ["mis reservas", "mis entradas", "mis compras", "mis tickets", "proximas reservas", "que reserve", "que compre", "tengo entradas", "tengo reservas"];

        private static readonly Regex VerboReservar = new(@"\b(comprar|compro|reservar|reservo|reserva|separar|separo|adquirir|quiero ir|quiero entradas?|necesito entradas?|dame entradas?)\b", RegexOptions.Compiled);
        private static readonly Regex CantidadConPalabra = new(@"\b(\d{1,2}|una|uno|dos|tres|cuatro|cinco|seis)\s+(entradas?|personas?|boletos?|tickets?|pases?|asistentes?)\b", RegexOptions.Compiled);
        private static readonly Regex CantidadPara = new(@"\bpara\s+(\d{1,2}|dos|tres|cuatro|cinco|seis)\b(?!\s*(soles|s/|pm|am|h\b|de\s))", RegexOptions.Compiled);
        private static readonly Regex Presupuesto = new(@"(hasta|maximo|max|menos de|no mas de|presupuesto de|tope de)\s*(s/\.?|s/)?\s*(\d{1,5}(?:[.,]\d{1,2})?)\s*(soles)?", RegexOptions.Compiled);

        private static readonly Dictionary<string, int> Numeros = new()
        { ["una"] = 1, ["uno"] = 1, ["dos"] = 2, ["tres"] = 3, ["cuatro"] = 4, ["cinco"] = 5, ["seis"] = 6 };

        public static Resultado Analizar(string? mensaje)
        {
            var texto = Normalizar(mensaje);
            if (texto.Length == 0) return new Resultado(false, false, null, null);

            var misReservas = PalabrasMisReservas.Any(texto.Contains);
            var reservar = !misReservas && VerboReservar.IsMatch(texto);

            int? cantidad = null;
            var m = CantidadConPalabra.Match(texto);
            if (!m.Success) m = CantidadPara.Match(texto);
            if (m.Success)
            {
                var valor = m.Groups[1].Value;
                cantidad = Numeros.TryGetValue(valor, out var n) ? n : int.Parse(valor, CultureInfo.InvariantCulture);
                if (cantidad < 1) cantidad = null;
            }

            decimal? presupuesto = null;
            var p = Presupuesto.Match(texto);
            if (p.Success && decimal.TryParse(p.Groups[3].Value.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var soles))
                presupuesto = soles;

            return new Resultado(reservar, misReservas, cantidad, presupuesto);
        }

        /// <summary>Minúsculas y sin tildes, para comparar "Reservá", "RESERVAR" o "reservar" igual.</summary>
        public static string Normalizar(string? texto)
        {
            if (string.IsNullOrWhiteSpace(texto)) return string.Empty;
            var sinTildes = texto.ToLowerInvariant().Normalize(NormalizationForm.FormD)
                                 .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark);
            return new string(sinTildes.ToArray()).Normalize(NormalizationForm.FormC);
        }
    }
}
