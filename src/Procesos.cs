using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;

namespace AfinaPC
{
    public sealed class Proceso
    {
        public int Id;
        public string Nombre;
        public string Ruta;       // null si Windows no deja consultarla
        public long Inicio;
        public int Sesion;
        public long Privada;      // memoria que solo usa este proceso
        public long EnRam;        // memoria física que ocupa ahora

        public bool SePuedeReabrir { get { return Ruta != null && Ruta.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) < 0; } }
    }

    public static class Procesos
    {
        static readonly Process Yo = Process.GetCurrentProcess();
        static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\";

        public static List<Proceso> Leer()
        {
            var lista = new List<Proceso>();
            foreach (var p in Process.GetProcesses())
                using (p)
                {
                    if (p.Id == 0) continue;
                    var x = new Proceso { Id = p.Id, Nombre = p.ProcessName, Sesion = p.SessionId, Privada = p.PrivateMemorySize64, EnRam = p.WorkingSet64 };
                    Nativo.DatosProceso(p.Id, out x.Ruta, out x.Inicio);
                    lista.Add(x);
                }
            return lista;
        }

        // Solo se actúa sobre programas de la sesión del usuario que no sean parte de Windows.
        public static bool Protegido(Proceso p)
        {
            return p.Ruta == null || p.Sesion != Yo.SessionId || p.Id == Yo.Id
                || p.Ruta.StartsWith(Windows, StringComparison.OrdinalIgnoreCase);
        }

        static void Exigir(Proceso p)
        {
            if (Protegido(p)) throw new InvalidOperationException(p.Nombre + " está protegido: es de Windows, de otra sesión o de esta app.");
        }

        // Pide cerrar como si se pulsara la X. Devuelve true si el programa se cerró.
        public static bool PedirCierre(Proceso p, int esperaMs)
        {
            Exigir(p);
            if (!Nativo.SigueAbierto(p.Id, p.Inicio)) return true;
            try
            {
                using (var x = Process.GetProcessById(p.Id))
                    if (!x.CloseMainWindow()) return false;
            }
            catch (ArgumentException) { return true; }
            catch (InvalidOperationException) { return true; }
            return Nativo.EsperarCierre(p.Id, p.Inicio, esperaMs);
        }

        public static void ForzarCierre(Proceso p)
        {
            Exigir(p);
            Nativo.Matar(p.Id, p.Inicio);
            if (!Nativo.EsperarCierre(p.Id, p.Inicio, 5000)) throw new InvalidOperationException(p.Nombre + " no se ha cerrado.");
        }

        // El Explorador lo abre sin permisos de administrador aunque esta app los tenga.
        public static void Reabrir(Proceso p)
        {
            using (Process.Start("explorer.exe", "\"" + p.Ruta + "\"")) { }
        }

        // Devuelve a cuántos procesos se les ha liberado memoria.
        public static int LiberarMemoria(IEnumerable<Proceso> procesos)
        {
            var hechos = 0;
            foreach (var p in procesos.Where(x => !Protegido(x)))
            {
                try { Nativo.VaciarMemoria(p.Id, p.Inicio); hechos++; }
                catch (Win32Exception) { }
                catch (InvalidOperationException) { }
            }
            return hechos;
        }
    }
}
