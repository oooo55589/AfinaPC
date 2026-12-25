using System;
using System.Collections.Generic;
using System.Linq;

namespace AfinaPC
{
    public sealed class Fuga
    {
        public Proceso Proceso;
        public long Crecimiento;
        public double BytesPorMinuto;
    }

    // Avisa de procesos cuya memoria privada sube de forma sostenida.
    public sealed class DetectorFugas
    {
        public static readonly TimeSpan Minimo = TimeSpan.FromMinutes(5);
        static readonly TimeSpan Maximo = TimeSpan.FromMinutes(30);
        const int Tramos = 5;
        const long CrecimientoMinimo = 50L << 20;

        sealed class Muestra { public DateTime Hora; public long Bytes; }

        readonly Dictionary<string, List<Muestra>> historial = new Dictionary<string, List<Muestra>>();
        DateTime ultima;
        public DateTime Desde { get; private set; }

        static string Clave(Proceso p) { return p.Id + ":" + p.Inicio + ":" + p.Nombre; }

        public void Anotar(DateTime ahora, List<Proceso> procesos)
        {
            // Tras suspender el equipo o cambiar la hora, los datos viejos no sirven.
            if (historial.Count == 0 || ahora < ultima || ahora - ultima > TimeSpan.FromMinutes(1))
            {
                historial.Clear();
                Desde = ahora;
            }
            ultima = ahora;

            var vivos = new HashSet<string>(procesos.Select(Clave));
            foreach (var k in historial.Keys.Where(k => !vivos.Contains(k)).ToList()) historial.Remove(k);
            foreach (var p in procesos)
            {
                List<Muestra> h;
                if (!historial.TryGetValue(Clave(p), out h)) historial[Clave(p)] = h = new List<Muestra>();
                h.Add(new Muestra { Hora = ahora, Bytes = p.Privada });
                h.RemoveAll(m => ahora - m.Hora > Maximo);
            }
        }

        public List<Fuga> Buscar(List<Proceso> procesos)
        {
            return procesos.Select(Evaluar).Where(f => f != null).OrderByDescending(f => f.BytesPorMinuto).ToList();
        }

        // Divide el historial en 5 tramos y compara el mínimo de cada uno. Usar mínimos descarta
        // la memoria que sube y baja; exigir subida en todos descarta la que sube al arrancar y se para.
        Fuga Evaluar(Proceso p)
        {
            List<Muestra> h;
            if (!historial.TryGetValue(Clave(p), out h) || h.Count < Tramos * 2) return null;
            var inicio = h[0].Hora;
            var duracion = h[h.Count - 1].Hora - inicio;
            if (duracion < Minimo) return null;

            var minimos = new long?[Tramos];
            foreach (var m in h)
            {
                var t = Math.Min(Tramos - 1, (int)((m.Hora - inicio).Ticks * Tramos / duracion.Ticks));
                minimos[t] = Math.Min(minimos[t] ?? long.MaxValue, m.Bytes);
            }
            if (minimos.Any(m => m == null)) return null;

            var primero = minimos[0].Value;
            var crecimiento = minimos[Tramos - 1].Value - primero;
            if (crecimiento < CrecimientoMinimo || crecimiento < primero / 10) return null;
            for (var i = 1; i < Tramos; i++)
                if (minimos[i].Value - minimos[i - 1].Value < crecimiento / 16) return null;

            return new Fuga
            {
                Proceso = p,
                Crecimiento = crecimiento,
                BytesPorMinuto = crecimiento / (duracion.TotalMinutes * (Tramos - 1) / Tramos)
            };
        }
    }
}
