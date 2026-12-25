using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Microsoft.Win32;

namespace AfinaPC
{
    // Ajustes reales de Windows. Solo acepta los nombres de esta lista.
    public sealed class Sistema : IAjustes
    {
        const string Gpu = @"Software\Microsoft\DirectX\UserGpuPreferences";

        static readonly Dictionary<string, string[]> Registro = new Dictionary<string, string[]>
        {
            { "juego.modo", new[] { @"Software\Microsoft\GameBar", "AutoGameModeEnabled" } },
            { "captura.juegos", new[] { @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled" } },
            { "captura.fondo", new[] { @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled" } },
            { "efectos.transparencia", new[] { @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency" } }
        };

        static readonly Dictionary<uint, string> Prioridades = new Dictionary<uint, string>
        {
            { 0x40, "Baja" }, { 0x4000, "Inferior a la normal" }, { 0x20, "Normal" },
            { 0x8000, "Superior a la normal" }, { 0x80, "Alta" }, { 0x100, "Tiempo real" }
        };

        readonly RegistryKey raiz;
        public Sistema() : this(Registry.CurrentUser) { }
        public Sistema(RegistryKey raiz) { this.raiz = raiz; } // los tests usan una clave de prueba

        public string Leer(string id)
        {
            if (Registro.ContainsKey(id)) return LeerValor(Registro[id][0], Registro[id][1]);
            if (id.StartsWith("gpu:")) return LeerGpu(LeerValor(Gpu, id.Substring(4)));
            if (id.StartsWith("prioridad:"))
            {
                var p = id.Split(':');
                try
                {
                    string nombre;
                    return Prioridades.TryGetValue(Nativo.Prioridad(int.Parse(p[1]), long.Parse(p[2])), out nombre) ? nombre : null;
                }
                catch (Win32Exception) { return null; }
                catch (InvalidOperationException) { return null; } // ya se cerró
            }
            switch (id)
            {
                case "energia.plan": return Nativo.PlanActivo().ToString();
                case "energia.modo": var m = Nativo.ModoEnchufado(); return m == null ? null : m.Value.ToString();
                case "efectos.animaciones": return Nativo.Animaciones() ? "1" : "0";
            }
            throw new ArgumentException("Ajuste desconocido: " + id);
        }

        public void Escribir(string id, string valor)
        {
            if (Registro.ContainsKey(id)) EscribirValor(Registro[id][0], Registro[id][1], valor == null ? null : (object)int.Parse(valor));
            else if (id.StartsWith("gpu:"))
            {
                var ruta = id.Substring(4);
                EscribirValor(Gpu, ruta, PonerGpu(LeerValor(Gpu, ruta), valor));
            }
            else if (id.StartsWith("prioridad:"))
            {
                var p = id.Split(':');
                Nativo.PonerPrioridad(int.Parse(p[1]), long.Parse(p[2]), Prioridades.First(x => x.Value == valor).Key);
            }
            else if (id == "energia.plan") Nativo.ActivarPlan(new Guid(valor));
            else if (id == "energia.modo") Nativo.PonerModoEnchufado(new Guid(valor));
            else if (id == "efectos.animaciones") Nativo.PonerAnimaciones(valor == "1");
            else throw new ArgumentException("Ajuste desconocido: " + id);
        }

        public bool PlanExiste(string plan) { return Nativo.Planes().Contains(new Guid(plan)); }

        string LeerValor(string clave, string nombre)
        {
            using (var k = raiz.OpenSubKey(clave))
            {
                var v = k == null ? null : k.GetValue(nombre);
                return v == null ? null : v.ToString();
            }
        }

        void EscribirValor(string clave, string nombre, object valor)
        {
            using (var k = raiz.CreateSubKey(clave))
            {
                if (valor == null) k.DeleteValue(nombre, false);
                else k.SetValue(nombre, valor); // int: DWORD, texto: REG_SZ
            }
        }

        // Windows guarda varias opciones en un texto: "SwapEffectUpgradeEnable=1;GpuPreference=2;".
        const string Opcion = "GpuPreference=";

        static IEnumerable<string> Partes(string texto)
        {
            return (texto ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
        }

        public static string LeerGpu(string texto)
        {
            var p = Partes(texto).FirstOrDefault(x => x.StartsWith(Opcion));
            return p == null ? null : p.Substring(Opcion.Length);
        }

        // Cambia solo la preferencia de GPU y conserva el resto.
        public static string PonerGpu(string texto, string valor)
        {
            var partes = Partes(texto).Where(x => !x.StartsWith(Opcion)).ToList();
            if (valor != null) partes.Add(Opcion + valor);
            return partes.Count == 0 ? null : string.Join(";", partes) + ";";
        }
    }
}
