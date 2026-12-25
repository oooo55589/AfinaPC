using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AfinaPC
{
    // Llamadas a Windows. Nada fuera de este archivo usa P/Invoke.
    internal static class Nativo
    {
        // ---------- Archivos ----------
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string ruta, uint acceso, uint compartir, IntPtr seguridad, uint modo, uint opciones, IntPtr plantilla);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetFinalPathNameByHandle(SafeFileHandle h, StringBuilder ruta, uint largo, uint opciones);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool SetFileInformationByHandle(SafeFileHandle h, int clase, ref byte borrar, uint largo);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle h, out InfoArchivo info);

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        struct InfoArchivo
        {
            public uint Atributos;
            public long Creado, Accedido, Modificado;
            public uint Volumen;
            public uint TamanoAlto, TamanoBajo;
            public uint Enlaces, IndiceAlto, IndiceBajo;
        }

        const uint Borrar = 0x10000, LeerAtributos = 0x80, AbrirExistente = 3;
        const uint NoSeguirEnlaces = 0x00200000, PermitirCarpetas = 0x02000000;

        static string RutaFinal(SafeFileHandle h)
        {
            var sb = new StringBuilder(32768);
            return GetFinalPathNameByHandle(h, sb, (uint)sb.Capacity, 0) == 0 ? null : sb.ToString();
        }

        public static string RutaRealDeCarpeta(string carpeta)
        {
            using (var h = CreateFile(carpeta, LeerAtributos, 7, IntPtr.Zero, AbrirExistente, PermitirCarpetas, IntPtr.Zero))
                return h.IsInvalid ? null : RutaFinal(h);
        }

        // Comprueba y borra a través del mismo handle: entre la comprobación y el borrado
        // nadie puede cambiar una carpeta por un enlace. Compartir = 0 rechaza archivos en uso.
        public static bool BorrarArchivo(string ruta, string rutaReal, long tamano, DateTime modificadoUtc)
        {
            using (var h = CreateFile(ruta, Borrar | LeerAtributos, 0, IntPtr.Zero, AbrirExistente, NoSeguirEnlaces, IntPtr.Zero))
            {
                InfoArchivo i;
                if (h.IsInvalid || !GetFileInformationByHandle(h, out i)) return false;
                if ((i.Atributos & 0x400) != 0) return false; // enlace
                if ((((long)i.TamanoAlto << 32) | i.TamanoBajo) != tamano) return false;
                if (i.Modificado != modificadoUtc.ToFileTimeUtc()) return false;
                if (!string.Equals(RutaFinal(h), rutaReal, StringComparison.OrdinalIgnoreCase)) return false;
                byte si = 1;
                return SetFileInformationByHandle(h, 4, ref si, 1);
            }
        }

        // ---------- Papelera ----------
        [StructLayout(LayoutKind.Sequential)]
        struct InfoPapelera { public int Largo; public long Bytes; public long Elementos; }
        [DllImport("shell32", CharSet = CharSet.Unicode)]
        static extern int SHQueryRecycleBin(string raiz, ref InfoPapelera info);
        [DllImport("shell32", CharSet = CharSet.Unicode)]
        static extern int SHEmptyRecycleBin(IntPtr ventana, string raiz, uint opciones);

        public static void Papelera(out long bytes, out long elementos)
        {
            var i = new InfoPapelera { Largo = Marshal.SizeOf(typeof(InfoPapelera)) };
            Marshal.ThrowExceptionForHR(SHQueryRecycleBin(null, ref i));
            bytes = i.Bytes; elementos = i.Elementos;
        }

        public static void VaciarPapelera()
        {
            Marshal.ThrowExceptionForHR(SHEmptyRecycleBin(IntPtr.Zero, null, 1)); // 1: la app ya pidió confirmación
        }

        // ---------- Memoria ----------
        [StructLayout(LayoutKind.Sequential)]
        struct EstadoMemoria
        {
            public uint Largo, Carga;
            public ulong Total, Libre, TotalPagina, LibrePagina, TotalVirtual, LibreVirtual, LibreExt;
        }
        [DllImport("kernel32", SetLastError = true)]
        static extern bool GlobalMemoryStatusEx(ref EstadoMemoria m);

        public static void Memoria(out long total, out long libre)
        {
            var m = new EstadoMemoria { Largo = (uint)Marshal.SizeOf(typeof(EstadoMemoria)) };
            if (!GlobalMemoryStatusEx(ref m)) throw new Win32Exception();
            total = (long)m.Total; libre = (long)m.Libre;
        }

        // ---------- Procesos ----------
        [DllImport("kernel32", SetLastError = true)]
        static extern SafeProcessHandle OpenProcess(uint acceso, bool heredar, int id);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool QueryFullProcessImageName(SafeProcessHandle h, uint opciones, StringBuilder ruta, ref uint largo);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool GetProcessTimes(SafeProcessHandle h, out long inicio, out long fin, out long nucleo, out long usuario);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool TerminateProcess(SafeProcessHandle h, uint codigo);
        [DllImport("kernel32", SetLastError = true)]
        static extern uint WaitForSingleObject(SafeProcessHandle h, uint ms);
        [DllImport("kernel32", SetLastError = true)]
        static extern uint GetPriorityClass(SafeProcessHandle h);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool SetPriorityClass(SafeProcessHandle h, uint clase);
        [DllImport("psapi", SetLastError = true)]
        static extern bool EmptyWorkingSet(SafeProcessHandle h);

        const uint Consultar = 0x1000, Terminar = 0x1, Cuota = 0x100, CambiarInfo = 0x200, Esperar = 0x100000;

        // Falla si el PID ya es de otro proceso: Windows reutiliza los números.
        static SafeProcessHandle Abrir(int id, long inicio, uint acceso)
        {
            var h = OpenProcess(acceso | Consultar | Esperar, false, id);
            if (h.IsInvalid) throw new Win32Exception();
            long i, a, b, c;
            if (GetProcessTimes(h, out i, out a, out b, out c) && i == inicio && WaitForSingleObject(h, 0) != 0) return h;
            h.Dispose();
            throw new InvalidOperationException("El proceso ya no está abierto.");
        }

        public static void DatosProceso(int id, out string ruta, out long inicio)
        {
            ruta = null; inicio = 0;
            using (var h = OpenProcess(Consultar, false, id))
            {
                if (h.IsInvalid) return;
                long a, b, c;
                if (!GetProcessTimes(h, out inicio, out a, out b, out c)) return;
                var sb = new StringBuilder(32768);
                var n = (uint)sb.Capacity;
                if (QueryFullProcessImageName(h, 0, sb, ref n)) ruta = sb.ToString();
            }
        }

        public static bool SigueAbierto(int id, long inicio)
        {
            try { Abrir(id, inicio, 0).Dispose(); return true; }
            catch (InvalidOperationException) { return false; }
            catch (Win32Exception e) { return e.NativeErrorCode == 5; } // sin permiso: existe
        }

        public static bool EsperarCierre(int id, long inicio, int ms)
        {
            try { using (var h = Abrir(id, inicio, 0)) return WaitForSingleObject(h, (uint)ms) == 0; }
            catch (Exception) { return !SigueAbierto(id, inicio); }
        }

        public static void Matar(int id, long inicio)
        {
            using (var h = Abrir(id, inicio, Terminar)) if (!TerminateProcess(h, 1)) throw new Win32Exception();
        }

        public static void VaciarMemoria(int id, long inicio)
        {
            using (var h = Abrir(id, inicio, Cuota)) if (!EmptyWorkingSet(h)) throw new Win32Exception();
        }

        public static uint Prioridad(int id, long inicio)
        {
            using (var h = Abrir(id, inicio, 0)) return GetPriorityClass(h);
        }

        public static void PonerPrioridad(int id, long inicio, uint clase)
        {
            using (var h = Abrir(id, inicio, CambiarInfo)) if (!SetPriorityClass(h, clase)) throw new Win32Exception();
        }

        // ---------- Energía ----------
        [DllImport("powrprof")]
        static extern uint PowerGetActiveScheme(IntPtr raiz, out IntPtr guid);
        [DllImport("powrprof")]
        static extern uint PowerSetActiveScheme(IntPtr raiz, ref Guid guid);
        [DllImport("powrprof")]
        static extern uint PowerEnumerate(IntPtr raiz, IntPtr plan, IntPtr grupo, uint tipo, uint indice, out Guid guid, ref uint largo);
        [DllImport("powrprof")]
        static extern uint PowerGetUserConfiguredACPowerMode(out Guid guid);
        [DllImport("powrprof")]
        static extern uint PowerSetUserConfiguredACPowerMode(ref Guid guid);
        [DllImport("kernel32")]
        static extern IntPtr LocalFree(IntPtr p);

        static void Exigir(uint error) { if (error != 0) throw new Win32Exception((int)error); }

        public static Guid PlanActivo()
        {
            IntPtr p;
            Exigir(PowerGetActiveScheme(IntPtr.Zero, out p));
            try { return (Guid)Marshal.PtrToStructure(p, typeof(Guid)); }
            finally { LocalFree(p); }
        }

        public static void ActivarPlan(Guid g) { Exigir(PowerSetActiveScheme(IntPtr.Zero, ref g)); }

        public static List<Guid> Planes()
        {
            var planes = new List<Guid>();
            Guid g;
            uint largo = 16;
            for (uint i = 0; PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16, i, out g, ref largo) == 0; i++)
            {
                planes.Add(g);
                largo = 16;
            }
            return planes;
        }

        // null: esta versión de Windows no ofrece modos de energía.
        public static Guid? ModoEnchufado()
        {
            Guid g;
            try { return PowerGetUserConfiguredACPowerMode(out g) == 0 ? g : (Guid?)null; }
            catch (EntryPointNotFoundException) { return null; }
        }

        public static void PonerModoEnchufado(Guid g) { Exigir(PowerSetUserConfiguredACPowerMode(ref g)); }

        // ---------- Animaciones ----------
        [DllImport("user32", SetLastError = true)]
        static extern bool SystemParametersInfo(uint accion, uint p, out int valor, uint opciones);
        [DllImport("user32", SetLastError = true)]
        static extern bool SystemParametersInfo(uint accion, uint p, IntPtr valor, uint opciones);

        public static bool Animaciones()
        {
            int v;
            if (!SystemParametersInfo(0x1042, 0, out v, 0)) throw new Win32Exception();
            return v != 0;
        }

        public static void PonerAnimaciones(bool si)
        {
            if (!SystemParametersInfo(0x1043, 0, new IntPtr(si ? 1 : 0), 3)) throw new Win32Exception();
        }
    }
}
