using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace AfinaPC
{
    public enum Perfil { Normal, Gaming, Competitivo }

    // Un ajuste es un nombre y un texto; null significa "sin valor".
    public interface IAjustes
    {
        string Leer(string id);
        void Escribir(string id, string valor);
        bool PlanExiste(string plan);
    }

    public static class Energia
    {
        public const string PlanEquilibrado = "381b4222-f694-41f0-9685-ff5bb260df2e";
        public const string PlanAltoRendimiento = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        public const string PlanAhorro = "a1841308-3541-4fab-bc81-f71556f20b4a";
        public const string ModoEquilibrado = "00000000-0000-0000-0000-000000000000";
        public const string ModoRendimiento = "ded574b5-45a0-4f42-8737-46345c09c238";
        public const string ModoEficiencia = "961cc777-2547-4f9d-8174-7d86181b8a7a";
    }

    [DataContract]
    public sealed class Cambio
    {
        [DataMember] public string Id;
        [DataMember] public string Original;
        [DataMember] public string Aplicado;
    }

    [DataContract]
    public sealed class Estado
    {
        [DataMember] public Perfil Perfil;
        [DataMember] public List<Cambio> Cambios;
    }

    public sealed class GestorPerfiles
    {
        readonly IAjustes ajustes;
        readonly string archivo;

        public Estado Estado { get; private set; } // null: no hay perfil aplicado
        public string Aviso { get; private set; }

        public GestorPerfiles(IAjustes ajustes, string carpeta)
        {
            this.ajustes = ajustes;
            Directory.CreateDirectory(carpeta);
            archivo = Path.Combine(carpeta, "estado.xml");
            if (!File.Exists(archivo)) return;
            try
            {
                using (var f = File.OpenRead(archivo)) Estado = (Estado)new DataContractSerializer(typeof(Estado)).ReadObject(f);
                if (Estado.Cambios == null) throw new SerializationException();
            }
            catch (Exception e)
            {
                if (!(e is SerializationException) && !(e is System.Xml.XmlException)) throw;
                Estado = null;
                var copia = Path.Combine(carpeta, "estado-dañado-" + DateTime.Now.ToString("yyyyMMddHHmmss") + ".xml");
                File.Move(archivo, copia);
                Aviso = "No se pudo leer el estado guardado, así que no se puede restaurar solo. Copia: " + copia;
            }
        }

        public static Dictionary<string, string> Definir(Perfil perfil, IAjustes s, IEnumerable<string> juegos)
        {
            var d = new Dictionary<string, string>();
            var plan = s.Leer("energia.plan");
            var hayModo = s.Leer("energia.modo") != null;

            if (perfil == Perfil.Normal)
            {
                if (s.PlanExiste(Energia.PlanEquilibrado)) d["energia.plan"] = Energia.PlanEquilibrado;
                if (hayModo) d["energia.modo"] = Energia.ModoEquilibrado;
                return d;
            }

            // Un plan propio o del fabricante se respeta.
            if (hayModo && plan == Energia.PlanEquilibrado) d["energia.modo"] = Energia.ModoRendimiento;
            else if ((plan == Energia.PlanEquilibrado || plan == Energia.PlanAhorro) && s.PlanExiste(Energia.PlanAltoRendimiento))
                d["energia.plan"] = Energia.PlanAltoRendimiento;
            d["juego.modo"] = "1";
            foreach (var j in juegos) d["gpu:" + j] = "2";

            if (perfil == Perfil.Competitivo)
            {
                d["captura.juegos"] = "0";
                d["captura.fondo"] = "0";
                d["efectos.transparencia"] = "0";
                d["efectos.animaciones"] = "0";
            }
            return d;
        }

        public List<string> Aplicar(Perfil perfil, IEnumerable<string> juegos)
        {
            var avisos = new List<string>();
            if (Estado != null)
            {
                avisos.AddRange(Restaurar());
                if (Estado != null) return avisos; // no se pisa un estado que aún hace falta
            }

            var cambios = Definir(perfil, ajustes, juegos)
                .Select(d => new Cambio { Id = d.Key, Original = ajustes.Leer(d.Key), Aplicado = d.Value })
                .Where(c => c.Original != c.Aplicado).ToList();
            Guardar(new Estado { Perfil = perfil, Cambios = cambios }); // antes de tocar nada

            foreach (var c in cambios)
            {
                try { ajustes.Escribir(c.Id, c.Aplicado); }
                catch (Exception e) { avisos.Add("No se pudo cambiar " + Describir(c.Id) + ": " + e.Message); }
            }
            return avisos;
        }

        public List<string> Restaurar()
        {
            var avisos = new List<string>();
            if (Estado == null) return avisos;
            var pendientes = new List<Cambio>();
            foreach (var c in Enumerable.Reverse(Estado.Cambios))
            {
                try
                {
                    var actual = ajustes.Leer(c.Id);
                    if (actual == c.Original) continue;
                    if (actual == c.Aplicado) ajustes.Escribir(c.Id, c.Original);
                    else if (!c.Id.StartsWith("prioridad:")) avisos.Add("Se deja como está " + Describir(c.Id) + ": se cambió después de aplicar el perfil.");
                }
                catch (Exception e)
                {
                    pendientes.Insert(0, c);
                    avisos.Add("No se pudo restaurar " + Describir(c.Id) + ": " + e.Message);
                }
            }
            if (pendientes.Count > 0) Guardar(new Estado { Perfil = Estado.Perfil, Cambios = pendientes });
            else { File.Delete(archivo); Estado = null; }
            return avisos;
        }

        // Sube la prioridad de los juegos de la lista que estén abiertos. Devuelve lo que ha pasado.
        public List<string> PriorizarJuegos(List<Proceso> procesos, ICollection<string> juegos)
        {
            var avisos = new List<string>();
            if (Estado == null || Estado.Perfil == Perfil.Normal) return avisos;
            var deseada = Estado.Perfil == Perfil.Competitivo ? "Alta" : "Superior a la normal";
            foreach (var p in procesos.Where(p => p.Ruta != null && !Procesos.Protegido(p) && juegos.Contains(p.Ruta, StringComparer.OrdinalIgnoreCase)))
            {
                var id = "prioridad:" + p.Id + ":" + p.Inicio;
                if (Estado.Cambios.Any(c => c.Id == id) || ajustes.Leer(id) != "Normal") continue;
                Estado.Cambios.Add(new Cambio { Id = id, Original = "Normal", Aplicado = deseada });
                Guardar(Estado);
                try { ajustes.Escribir(id, deseada); avisos.Add(p.Nombre + ": prioridad " + deseada.ToLower() + "."); }
                catch (Exception e) { avisos.Add(p.Nombre + " no deja cambiar su prioridad: " + e.Message); }
            }
            return avisos;
        }

        // Escribe en un archivo aparte y lo cambia de golpe: un corte de luz no deja el estado a medias.
        void Guardar(Estado nuevo)
        {
            var temporal = archivo + ".tmp";
            using (var f = File.Create(temporal))
            {
                new DataContractSerializer(typeof(Estado)).WriteObject(f, nuevo);
                f.Flush(true);
            }
            if (File.Exists(archivo)) File.Replace(temporal, archivo, null);
            else File.Move(temporal, archivo);
            Estado = nuevo;
        }

        public static string Describir(string id)
        {
            if (id.StartsWith("gpu:")) return "la gráfica preferida de " + Path.GetFileName(id.Substring(4));
            if (id.StartsWith("prioridad:")) return "la prioridad de un juego abierto";
            switch (id)
            {
                case "energia.plan": return "el plan de energía";
                case "energia.modo": return "el modo de energía con el equipo enchufado";
                case "juego.modo": return "el Modo de juego";
                case "captura.juegos": return "la grabación de Xbox Game Bar";
                case "captura.fondo": return "la grabación en segundo plano";
                case "efectos.transparencia": return "las transparencias de Windows";
                case "efectos.animaciones": return "las animaciones de Windows";
                default: return id;
            }
        }
    }
}
