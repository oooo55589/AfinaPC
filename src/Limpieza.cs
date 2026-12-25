using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;

namespace AfinaPC
{
    public sealed class Categoria
    {
        public string Nombre { get; set; }
        public string Explicacion { get; set; }
        public string[] Carpetas { get; set; }
        public int DiasMinimos { get; set; }
        public string Programa { get; set; } // debe estar cerrado para limpiar
        public bool Marcada { get; set; }
    }

    public sealed class Archivo
    {
        public string Ruta { get; set; }
        public long Tamano { get; set; }
        public DateTime ModificadoUtc { get; set; }
        public string RutaReal { get; set; }
        public string TamanoTexto { get { return Texto.Tamano(Tamano); } }
    }

    public sealed class ResultadoLimpieza
    {
        public int Borrados, Saltados;
        public long Bytes;
    }

    public static class Limpieza
    {
        static string Local(string resto)
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), resto);
        }

        public static List<Categoria> DelUsuario()
        {
            var lista = new List<Categoria>
            {
                new Categoria
                {
                    Nombre = "Temporales de programas", Marcada = true, DiasMinimos = 7, Carpetas = new[] { Local("Temp") },
                    Explicacion = "Restos de programas e instaladores. Solo archivos con más de 7 días."
                },
                new Categoria
                {
                    Nombre = "Informes de errores", Marcada = true,
                    Carpetas = new[] { Local("CrashDumps"), Local(@"Microsoft\Windows\WER\ReportArchive"), Local(@"Microsoft\Windows\WER\ReportQueue") },
                    Explicacion = "Copias que Windows guarda cuando un programa falla."
                },
                new Categoria
                {
                    Nombre = "Caché de gráficos",
                    Carpetas = new[] { Local("D3DSCache"), Local(@"NVIDIA\DXCache"), Local(@"NVIDIA\GLCache"), Local(@"AMD\DxCache"), Local(@"AMD\DxcCache") },
                    Explicacion = "Los juegos la vuelven a crear: la primera partida puede ir a tirones."
                }
            };
            AnadirNavegador(lista, "Chrome", "chrome", Local(@"Google\Chrome\User Data"));
            AnadirNavegador(lista, "Edge", "msedge", Local(@"Microsoft\Edge\User Data"));
            AnadirNavegador(lista, "Brave", "brave", Local(@"BraveSoftware\Brave-Browser\User Data"));
            AnadirNavegador(lista, "Firefox", "firefox", Local(@"Mozilla\Firefox\Profiles"));
            return lista;
        }

        public static List<Categoria> DeWindows()
        {
            var datos = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return new List<Categoria>
            {
                new Categoria
                {
                    Nombre = "Temporales de Windows", Marcada = true, DiasMinimos = 7,
                    Carpetas = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp") },
                    Explicacion = "Restos de instalaciones y servicios. Solo archivos con más de 7 días."
                },
                new Categoria
                {
                    Nombre = "Informes de errores de Windows", Marcada = true,
                    Carpetas = new[] { Path.Combine(datos, @"Microsoft\Windows\WER\ReportArchive"), Path.Combine(datos, @"Microsoft\Windows\WER\ReportQueue") },
                    Explicacion = "Copias que Windows guarda cuando falla algo del sistema."
                }
            };
        }

        static void AnadirNavegador(List<Categoria> lista, string nombre, string programa, string perfiles)
        {
            var carpetas = CarpetasDeCache(perfiles);
            if (carpetas.Length > 0)
                lista.Add(new Categoria
                {
                    Nombre = "Caché de " + nombre, Programa = programa, Carpetas = carpetas,
                    Explicacion = "No toca contraseñas, historial ni sesiones. " + nombre + " tiene que estar cerrado."
                });
        }

        // Solo carpetas de caché con nombre conocido dentro de cada perfil del navegador.
        public static string[] CarpetasDeCache(string perfiles)
        {
            if (!Directory.Exists(perfiles)) return new string[0];
            try
            {
                return Directory.GetDirectories(perfiles)
                    .SelectMany(p => new[] { @"Cache\Cache_Data", "Code Cache", "GPUCache", "cache2" }.Select(c => Path.Combine(p, c)))
                    .Where(Directory.Exists).ToArray();
            }
            catch (UnauthorizedAccessException) { return new string[0]; }
            catch (IOException) { return new string[0]; }
        }

        public static List<Archivo> Analizar(Categoria c, DateTime ahoraUtc)
        {
            var archivos = new List<Archivo>();
            var limite = ahoraUtc.AddDays(-c.DiasMinimos);
            foreach (var raiz in c.Carpetas)
            {
                var inicio = new DirectoryInfo(raiz);
                if (!inicio.Exists || EsEnlace(inicio)) continue;
                var real = Nativo.RutaRealDeCarpeta(inicio.FullName);
                if (real == null) continue;

                var pendientes = new Stack<DirectoryInfo>();
                pendientes.Push(inicio);
                while (pendientes.Count > 0)
                {
                    FileSystemInfo[] contenido;
                    try { contenido = pendientes.Pop().GetFileSystemInfos(); }
                    catch (UnauthorizedAccessException) { continue; }
                    catch (IOException) { continue; }
                    catch (SecurityException) { continue; }

                    foreach (var e in contenido)
                    {
                        if (EsEnlace(e)) continue;
                        var carpeta = e as DirectoryInfo;
                        if (carpeta != null) { pendientes.Push(carpeta); continue; }
                        // Un instalador puede extraer archivos con fecha antigua: cuenta también la de creación.
                        if (c.DiasMinimos > 0 && (e.LastWriteTimeUtc > limite || e.CreationTimeUtc > limite)) continue;
                        archivos.Add(new Archivo
                        {
                            Ruta = e.FullName,
                            Tamano = ((FileInfo)e).Length,
                            ModificadoUtc = e.LastWriteTimeUtc,
                            RutaReal = real + e.FullName.Substring(inicio.FullName.Length)
                        });
                    }
                }
            }
            return archivos;
        }

        static bool EsEnlace(FileSystemInfo e) { return (e.Attributes & FileAttributes.ReparsePoint) != 0; }

        public static ResultadoLimpieza Borrar(IEnumerable<Archivo> archivos)
        {
            var r = new ResultadoLimpieza();
            foreach (var a in archivos)
            {
                if (Nativo.BorrarArchivo(a.Ruta, a.RutaReal, a.Tamano, a.ModificadoUtc)) { r.Borrados++; r.Bytes += a.Tamano; }
                else r.Saltados++;
            }
            return r;
        }
    }

    public static class Texto
    {
        public static string Tamano(long bytes)
        {
            if (bytes >= 1L << 30) return (bytes / (double)(1L << 30)).ToString("0.0") + " GB";
            if (bytes >= 1L << 20) return (bytes / (double)(1L << 20)).ToString("0") + " MB";
            return (bytes / 1024.0).ToString("0") + " KB";
        }
    }
}
