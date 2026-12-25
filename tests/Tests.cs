using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace AfinaPC
{
    // Ajustes de mentira: los perfiles se prueban sin tocar Windows.
    sealed class AjustesFalsos : IAjustes
    {
        public readonly Dictionary<string, string> Valores = new Dictionary<string, string>
        {
            { "energia.plan", Energia.PlanEquilibrado }, { "energia.modo", Energia.ModoEquilibrado },
            { "efectos.animaciones", "1" }, { "efectos.transparencia", "1" }
        };
        public Action<string> AlEscribir = id => { };
        public string Leer(string id) { string v; return Valores.TryGetValue(id, out v) ? v : null; }
        public void Escribir(string id, string valor)
        {
            AlEscribir(id);
            if (valor == null) Valores.Remove(id); else Valores[id] = valor;
        }
        public bool PlanExiste(string plan) { return plan == Energia.PlanEquilibrado; }
        public string Foto() { return string.Join("|", Valores.OrderBy(v => v.Key).Select(v => v.Key + "=" + v.Value)); }
    }

    sealed class Apagon : Exception { }

    static class Tests
    {
        static string carpeta;

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "dormir") { Thread.Sleep(60000); return 0; }
            if (args.Length == 2 && args[0] == "capturas") { Capturas.Hacer(args[1]); return 0; }

            var fallos = 0;
            foreach (var t in typeof(Tests).GetMethods(BindingFlags.Static | BindingFlags.NonPublic).Where(m => m.Name.StartsWith("Prueba_")))
            {
                carpeta = Path.Combine(Path.GetTempPath(), "AfinaPC-tests-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(carpeta);
                try { t.Invoke(null, null); Console.WriteLine("ok     " + t.Name.Substring(7)); }
                catch (TargetInvocationException e) { fallos++; Console.WriteLine("FALLA  " + t.Name.Substring(7) + ": " + e.InnerException); }
                finally { Quitar(carpeta); }
            }
            Console.WriteLine(fallos == 0 ? "Todos los tests pasan." : fallos + " tests fallan.");
            return fallos;
        }

        static void Es(bool condicion, string que) { if (!condicion) throw new Exception(que); }
        static void Igual(object esperado, object real) { if (!Equals(esperado, real)) throw new Exception("esperado <" + esperado + ">, real <" + real + ">"); }

        // Quita primero los enlaces para no borrar nunca su destino.
        static void Quitar(string ruta)
        {
            foreach (var d in Directory.GetDirectories(ruta))
                if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) Directory.Delete(d); else Quitar(d);
            foreach (var f in Directory.GetFiles(ruta)) File.Delete(f);
            Directory.Delete(ruta);
        }

        static string Crear(string relativa, int dias)
        {
            var f = Path.Combine(carpeta, relativa);
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            File.WriteAllText(f, "contenido");
            File.SetCreationTimeUtc(f, DateTime.UtcNow.AddDays(-dias));
            File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(-dias));
            return f;
        }

        static void Junction(string enlace, string destino)
        {
            using (var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + enlace + "\" \"" + destino + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
                p.WaitForExit();
            Es((File.GetAttributes(enlace) & FileAttributes.ReparsePoint) != 0, "no se creó la junction");
        }

        static List<Archivo> Analizar(int dias)
        {
            return Limpieza.Analizar(new Categoria { Carpetas = new[] { Path.Combine(carpeta, "raiz") }, DiasMinimos = dias }, DateTime.UtcNow);
        }

        // ---------- Limpieza ----------
        static void Prueba_limpieza_solo_elige_archivos_antiguos()
        {
            var viejo = Crear(@"raiz\sub\viejo.tmp", 10);
            Crear(@"raiz\nuevo.tmp", 1);
            var extraido = Crear(@"raiz\extraido.tmp", 10);
            File.SetCreationTimeUtc(extraido, DateTime.UtcNow);
            Igual(viejo, Analizar(7).Single().Ruta);
            Igual(3, Analizar(0).Count);
        }

        static void Prueba_limpieza_analizar_no_borra_y_borrar_si()
        {
            var a = Crear(@"raiz\a.tmp", 10);
            var lista = Analizar(7);
            Es(File.Exists(a), "analizar ha borrado");
            var r = Limpieza.Borrar(lista);
            Es(!File.Exists(a), "no se borró");
            Igual(1, r.Borrados); Igual(9L, r.Bytes); Igual(0, r.Saltados);
        }

        static void Prueba_limpieza_no_sigue_enlaces()
        {
            var fuera = Crear(@"fuera\importante.txt", 10);
            Crear(@"raiz\a.tmp", 10);
            Junction(Path.Combine(carpeta, @"raiz\enlace"), Path.Combine(carpeta, "fuera"));
            Limpieza.Borrar(Analizar(0));
            Es(File.Exists(fuera), "se siguió un enlace");
            var raizEnlazada = new Categoria { Carpetas = new[] { Path.Combine(carpeta, @"raiz\enlace") } };
            Igual(0, Limpieza.Analizar(raizEnlazada, DateTime.UtcNow).Count);
        }

        static void Prueba_limpieza_carpeta_cambiada_por_enlace_tras_analizar()
        {
            var victima = Crear(@"fuera\a.tmp", 10);
            var original = Crear(@"raiz\sub\a.tmp", 10);
            File.SetLastWriteTimeUtc(victima, File.GetLastWriteTimeUtc(original)); // mismo tamaño y fecha
            var lista = Analizar(7);
            File.Delete(original);
            Directory.Delete(Path.GetDirectoryName(original));
            Junction(Path.GetDirectoryName(original), Path.GetDirectoryName(victima));
            Igual(1, Limpieza.Borrar(lista).Saltados);
            Es(File.Exists(victima), "se borró un archivo de fuera");
        }

        static void Prueba_limpieza_salta_archivos_en_uso_o_cambiados()
        {
            var usado = Crear(@"raiz\usado.tmp", 10);
            var cambiado = Crear(@"raiz\cambiado.tmp", 10);
            var lista = Analizar(7);
            File.AppendAllText(cambiado, "más");
            using (new FileStream(usado, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                Igual(2, Limpieza.Borrar(lista).Saltados);
            Es(File.Exists(usado) && File.Exists(cambiado), "se borró un archivo en uso o cambiado");
        }

        static void Prueba_limpieza_navegador_solo_cache()
        {
            Crear(@"User Data\Default\Login Data", 10);
            Crear(@"User Data\Default\Network\Cookies", 10);
            Crear(@"User Data\Default\Cache\Cache_Data\f_1", 10);
            Igual(Path.Combine(carpeta, @"User Data\Default\Cache\Cache_Data"), Limpieza.CarpetasDeCache(Path.Combine(carpeta, "User Data")).Single());
        }

        static void Prueba_limpieza_rutas_reales_permitidas()
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + @"\";
            foreach (var c in Limpieza.DelUsuario().SelectMany(c => c.Carpetas))
                Es(c.StartsWith(local) && c.Length > local.Length, "ruta fuera de lugar: " + c);
            foreach (var c in Limpieza.DeWindows().SelectMany(c => c.Carpetas))
                Es(c.EndsWith(@"\Temp") || c.Contains(@"\WER\Report"), "ruta fuera de lugar: " + c);
        }

        // ---------- Fugas ----------
        static int Fugas(int minutos, Func<double, double> megas, int huecoEnMinuto = -1)
        {
            var d = new DetectorFugas();
            var t = new DateTime(2026, 1, 1);
            var p = new Proceso { Id = 5, Nombre = "x", Inicio = 1 };
            for (var s = 0; s <= minutos * 60; s += 10)
            {
                if (s == huecoEnMinuto * 60) t = t.AddHours(1);
                p.Privada = (long)(megas(s / 60.0) * (1 << 20));
                d.Anotar(t.AddSeconds(s), new List<Proceso> { p });
            }
            return d.Buscar(new List<Proceso> { p }).Count;
        }

        static void Prueba_fugas_detecta_subida_sostenida() { Igual(1, Fugas(10, m => 200 + 20 * m)); }
        static void Prueba_fugas_detecta_subida_con_altibajos() { Igual(1, Fugas(10, m => 200 + 20 * m + 30 * Math.Sin(m * 20))); }
        static void Prueba_fugas_ignora_consumo_estable() { Igual(0, Fugas(10, m => 2000)); }
        static void Prueba_fugas_ignora_dientes_de_sierra() { Igual(0, Fugas(20, m => 200 + 100 * (m % 2))); }
        static void Prueba_fugas_ignora_arranque_que_se_estabiliza() { Igual(0, Fugas(20, m => m < 3 ? 100 + 200 * m : 700 + m / 100)); }
        static void Prueba_fugas_ignora_subidas_pequenas() { Igual(0, Fugas(10, m => 200 + m)); }
        static void Prueba_fugas_espera_cinco_minutos() { Igual(0, Fugas(4, m => 200 + 50 * m)); }
        static void Prueba_fugas_empieza_de_cero_tras_suspender() { Igual(0, Fugas(10, m => 200 + 20 * m, 7)); }

        static void Prueba_fugas_no_mezcla_procesos_con_el_mismo_pid()
        {
            var d = new DetectorFugas();
            var p = new Proceso { Id = 5, Nombre = "x" };
            for (var s = 0; s <= 600; s += 10)
            {
                p.Inicio = s < 400 ? 1 : 2;
                p.Privada = (200L + s) << 20;
                d.Anotar(new DateTime(2026, 1, 1).AddSeconds(s), new List<Proceso> { p });
            }
            Igual(0, d.Buscar(new List<Proceso> { p }).Count);
        }

        // ---------- Perfiles ----------
        static readonly string[] Juegos = { @"C:\Juegos\uno.exe" };

        static void Prueba_perfiles_aplicar_y_restaurar_deja_todo_igual()
        {
            foreach (Perfil perfil in Enum.GetValues(typeof(Perfil)))
            {
                var a = new AjustesFalsos();
                a.Valores["energia.modo"] = Energia.ModoEficiencia;
                var antes = a.Foto();
                var g = new GestorPerfiles(a, carpeta);
                Igual(0, g.Aplicar(perfil, Juegos).Count);
                Es(a.Foto() != antes, "no cambió nada");
                Igual(0, g.Restaurar().Count);
                Igual(antes, a.Foto());
                Es(g.Estado == null && !File.Exists(Path.Combine(carpeta, "estado.xml")), "queda estado");
            }
        }

        static void Prueba_perfiles_son_distintos()
        {
            var a = new AjustesFalsos();
            var n = GestorPerfiles.Definir(Perfil.Normal, a, Juegos);
            var g = GestorPerfiles.Definir(Perfil.Gaming, a, Juegos);
            var c = GestorPerfiles.Definir(Perfil.Competitivo, a, Juegos);
            Igual(Energia.ModoEquilibrado, n["energia.modo"]);
            Igual(Energia.ModoRendimiento, g["energia.modo"]);
            Igual("2", g["gpu:" + Juegos[0]]);
            Es(!g.ContainsKey("efectos.animaciones") && g.All(x => c[x.Key] == x.Value) && c.Count == g.Count + 4, "definiciones");
        }

        static void Prueba_perfiles_respeta_un_plan_de_energia_propio()
        {
            var a = new AjustesFalsos();
            a.Valores["energia.plan"] = Guid.NewGuid().ToString();
            Es(!GestorPerfiles.Definir(Perfil.Gaming, a, Juegos).Keys.Any(k => k.StartsWith("energia")), "cambia la energía");
        }

        // Corta la app en cada paso posible y comprueba que al abrirla de nuevo se puede restaurar.
        static void Prueba_perfiles_se_restauran_si_la_app_se_corta()
        {
            for (var corte = 0; corte < 8; corte++)
            {
                var a = new AjustesFalsos();
                var antes = a.Foto();
                var g = new GestorPerfiles(a, carpeta);
                var paso = 0;
                a.AlEscribir = id =>
                {
                    Es(File.Exists(Path.Combine(carpeta, "estado.xml")), "se escribe antes de guardar");
                    if (paso++ >= corte) throw new Apagon();
                };
                g.Aplicar(Perfil.Competitivo, Juegos);
                a.AlEscribir = id => { };
                var otra = new GestorPerfiles(a, carpeta);
                Igual(Perfil.Competitivo, otra.Estado.Perfil);
                Igual(0, otra.Restaurar().Count);
                Igual(antes, a.Foto());
            }
        }

        static void Prueba_perfiles_cambiar_de_perfil_conserva_el_original()
        {
            var a = new AjustesFalsos();
            var antes = a.Foto();
            new GestorPerfiles(a, carpeta).Aplicar(Perfil.Competitivo, Juegos);
            var g = new GestorPerfiles(a, carpeta);
            g.Aplicar(Perfil.Gaming, Juegos);
            Igual("1", a.Leer("efectos.animaciones"));
            g.Aplicar(Perfil.Normal, Juegos);
            g.Restaurar();
            Igual(antes, a.Foto());
        }

        static void Prueba_perfiles_no_pisa_lo_que_cambio_el_usuario()
        {
            var a = new AjustesFalsos();
            var g = new GestorPerfiles(a, carpeta);
            g.Aplicar(Perfil.Gaming, Juegos);
            a.Valores["energia.modo"] = Energia.ModoEficiencia;
            Igual(1, g.Restaurar().Count);
            Igual(Energia.ModoEficiencia, a.Leer("energia.modo"));
        }

        static void Prueba_perfiles_si_falla_restaurar_no_pierde_el_original()
        {
            var a = new AjustesFalsos();
            var antes = a.Foto();
            var g = new GestorPerfiles(a, carpeta);
            g.Aplicar(Perfil.Competitivo, Juegos);
            a.AlEscribir = id => { if (id == "energia.modo") throw new Apagon(); };
            Igual(1, g.Restaurar().Count);
            g.Aplicar(Perfil.Normal, Juegos); // no debe pisar lo pendiente
            Igual(Perfil.Competitivo, g.Estado.Perfil);
            a.AlEscribir = id => { };
            new GestorPerfiles(a, carpeta).Restaurar();
            Igual(antes, a.Foto());
        }

        static void Prueba_perfiles_estado_ilegible_se_aparta()
        {
            File.WriteAllText(Path.Combine(carpeta, "estado.xml"), "<roto");
            var g = new GestorPerfiles(new AjustesFalsos(), carpeta);
            Es(g.Estado == null && g.Aviso != null, "sin aviso");
            Igual(1, Directory.GetFiles(carpeta, "estado-dañado-*").Length);
        }

        // ---------- Ajustes reales, en una clave de registro de prueba ----------
        static void Prueba_gpu_conserva_las_demas_opciones()
        {
            Igual("SwapEffectUpgradeEnable=0;GpuPreference=2;", Sistema.PonerGpu("GpuPreference=1;SwapEffectUpgradeEnable=0;", "2"));
            Igual("AppStatus=0;", Sistema.PonerGpu("AppStatus=0;GpuPreference=2;", null));
            Igual(null, Sistema.PonerGpu("GpuPreference=2;", null));
            Igual("2", Sistema.LeerGpu("AppStatus=0;GpuPreference=2;"));
            Igual(null, Sistema.LeerGpu("AppStatus=0;"));
        }

        static void Prueba_registro_ida_y_vuelta()
        {
            var nombre = @"Software\AfinaPC-tests-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(nombre))
                {
                    var s = new Sistema(k);
                    foreach (var id in new[] { "juego.modo", "captura.juegos", "captura.fondo", "efectos.transparencia", @"gpu:C:\x.exe" })
                    {
                        Igual(null, s.Leer(id));
                        s.Escribir(id, "1"); Igual("1", s.Leer(id));
                        s.Escribir(id, null); Igual(null, s.Leer(id));
                    }
                    s.Escribir("juego.modo", "1");
                    using (var j = k.OpenSubKey(@"Software\Microsoft\GameBar")) Igual(RegistryValueKind.DWord, j.GetValueKind("AutoGameModeEnabled"));
                }
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(nombre, false); }
        }

        static void Prueba_ajustes_desconocidos_se_rechazan()
        {
            try { new Sistema().Escribir("otra.cosa", "1"); } catch (ArgumentException) { return; }
            throw new Exception("aceptado");
        }

        static void Prueba_leer_ajustes_del_equipo()
        {
            var s = new Sistema();
            Es(s.PlanExiste(s.Leer("energia.plan")), "el plan activo no está en la lista");
            Es(s.Leer("efectos.animaciones") != null, "animaciones");
            long total, libre;
            Nativo.Memoria(out total, out libre);
            Es(libre > 0 && total > libre, "memoria");
        }

        // ---------- Procesos: solo contra un proceso hijo de prueba ----------
        static void Prueba_procesos_acciones_sobre_un_hijo()
        {
            using (var hijo = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "dormir") { UseShellExecute = false, CreateNoWindow = true }))
                try
                {
                    hijo.PriorityClass = ProcessPriorityClass.Normal; // hereda una inferior en GitHub Actions
                    Thread.Sleep(1500);
                    var p = Procesos.Leer().Single(x => x.Id == hijo.Id);
                    Es(!Procesos.Protegido(p), "protegido");

                    Igual(1, Procesos.LiberarMemoria(new[] { p }));
                    var despues = Procesos.Leer().Single(x => x.Id == hijo.Id).EnRam;
                    Es(despues < p.EnRam, "no bajó: " + p.EnRam + " -> " + despues);

                    var ajustes = new AjustesFalsos();
                    var s = new Sistema();
                    var id = "prioridad:" + p.Id + ":" + p.Inicio;
                    Igual("Normal", s.Leer(id));
                    s.Escribir(id, "Alta"); Igual("Alta", s.Leer(id));
                    s.Escribir(id, "Normal");

                    ajustes.Valores[id] = "Normal";
                    var g = new GestorPerfiles(ajustes, carpeta);
                    g.Aplicar(Perfil.Competitivo, new string[0]);
                    Igual(1, g.PriorizarJuegos(new List<Proceso> { p }, new[] { p.Ruta.ToUpper() }).Count);
                    Igual("Alta", ajustes.Leer(id));
                    Igual(0, g.PriorizarJuegos(new List<Proceso> { p }, new[] { p.Ruta }).Count);
                    new GestorPerfiles(ajustes, carpeta).Restaurar();
                    Igual("Normal", ajustes.Leer(id));

                    var otro = new Proceso { Id = p.Id, Nombre = p.Nombre, Ruta = p.Ruta, Sesion = p.Sesion, Inicio = p.Inicio + 1 };
                    try { Procesos.ForzarCierre(otro); throw new Exception("cerró un PID reutilizado"); } catch (InvalidOperationException) { }
                    Es(!hijo.HasExited, "se cerró");

                    Es(!Procesos.PedirCierre(p, 100), "no tiene ventana y dice que se cerró");
                    Procesos.ForzarCierre(p);
                    Es(hijo.WaitForExit(1000), "sigue abierto");
                    Es(Procesos.PedirCierre(p, 100), "ya estaba cerrado");
                }
                finally { if (!hijo.HasExited) hijo.Kill(); }
        }

        static void Prueba_procesos_de_windows_protegidos()
        {
            foreach (var p in Procesos.Leer().Where(p => p.Id == 4 || p.Id == Process.GetCurrentProcess().Id || new[] { "csrss", "winlogon", "dwm", "explorer", "svchost" }.Contains(p.Nombre)))
                Es(Procesos.Protegido(p), p.Nombre);
        }

        // ---------- Interfaz ----------
        static void Prueba_ventana_se_carga()
        {
            var v = new Ventana(new AjustesFalsos(), new List<Categoria>(), () => new List<Proceso>(), carpeta, false);
            Igual("Ningún perfil aplicado", ((TextBlock)v.W.FindName("PerfilActivo")).Text);
            v = new Ventana(new AjustesFalsos(), Limpieza.DeWindows(), null, carpeta, true);
            Igual(2, ((StackPanel)v.W.FindName("Categorias")).Children.Count);
        }
    }

    // Tests.exe capturas <carpeta>: dibuja la ventana real con datos de ejemplo, sin datos del equipo.
    static class Capturas
    {
        public static void Hacer(string destino)
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            const string demo = @"C:\ProgramData\AfinaPC-demo";
            if (Directory.Exists(demo)) throw new Exception("Ya existe " + demo);
            var azar = new Random(1);
            foreach (var d in new[] { @"Temp\instalador", @"Temp\actualizacion", @"Informes" })
            {
                Directory.CreateDirectory(Path.Combine(demo, d));
                for (var i = 1; i <= 9; i++)
                    using (var f = File.Create(Path.Combine(demo, d, "resto-" + i + ".tmp"))) f.SetLength(azar.Next(1, 40) << 20);
            }
            var datos = Path.Combine(demo, "datos");
            Directory.CreateDirectory(datos);
            var juegos = new[] { @"C:\Juegos\Carreras\carreras.exe", @"C:\Juegos\Arena\arena.exe" };
            File.WriteAllLines(Path.Combine(datos, "juegos.txt"), juegos);

            var nombres = new[] { "arena", "navegador", "musica", "editor", "chat", "notas", "fotos", "correo" };
            var procesos = nombres.Select((n, i) => new Proceso
            {
                Id = 4000 + i * 212, Nombre = n, Ruta = @"C:\Programas\" + n + ".exe", Inicio = 1, Sesion = Process.GetCurrentProcess().SessionId,
                EnRam = (long)(2600 / (i + 1.0)) << 20, Privada = (long)(3100 / (i + 1.0)) << 20
            }).ToList();
            var categorias = new List<Categoria>
            {
                new Categoria { Nombre = "Temporales de programas", Marcada = true, Carpetas = new[] { demo + @"\Temp" }, Explicacion = Limpieza.DelUsuario()[0].Explicacion },
                new Categoria { Nombre = "Informes de errores", Marcada = true, Carpetas = new[] { demo + @"\Informes" }, Explicacion = Limpieza.DelUsuario()[1].Explicacion }
            };
            try
            {
                var ajustes = new AjustesFalsos();
                new GestorPerfiles(ajustes, datos).Aplicar(Perfil.Gaming, juegos);
                var v = new Ventana(ajustes, categorias, () => procesos, datos, false);
                v.W.WindowStartupLocation = WindowStartupLocation.Manual;
                v.W.Left = -4000; v.W.ShowActivated = false; v.W.ShowInTaskbar = false;
                v.W.Show();
                Esperar(3000);
                ((TextBlock)v.W.FindName("Equipo")).Text = "Procesador: ejemplo. Gráfica: ejemplo.";
                ((TextBlock)v.W.FindName("RamTexto")).Text = "En uso: 9.8 GB de 15.7 GB. Libre: 5.9 GB.";
                ((ProgressBar)v.W.FindName("RamBarra")).Value = 62;
                ((TextBlock)v.W.FindName("Mensaje")).Text = "Listo.";
                v.PintarFugas(new List<Fuga> { new Fuga { Proceso = procesos[4], Crecimiento = 412L << 20, BytesPorMinuto = 21 << 20 } });
                Directory.CreateDirectory(destino);
                foreach (var t in new[] { "Perfiles", "Ram", "Fugas", "CpuGpu", "Limpieza" })
                {
                    ((TabItem)v.W.FindName("Tab" + t)).IsSelected = true;
                    if (t == "Limpieza") ((Button)v.W.FindName("Analizar")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Esperar(1200);
                    var raiz = (FrameworkElement)v.W.Content;
                    var mapa = new RenderTargetBitmap((int)raiz.ActualWidth, (int)raiz.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    var fondo = new DrawingVisual();
                    using (var dc = fondo.RenderOpen()) dc.DrawRectangle(v.W.Background, null, new Rect(raiz.RenderSize));
                    mapa.Render(fondo);
                    mapa.Render(raiz);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(mapa));
                    using (var f = File.Create(Path.Combine(destino, t.ToLower() + ".png"))) png.Save(f);
                }
                v.W.Close();
            }
            finally { Directory.Delete(demo, true); }
        }

        static void Esperar(int ms)
        {
            var marco = new DispatcherFrame();
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (s, e) => { t.Stop(); marco.Continue = false; };
            t.Start();
            Dispatcher.PushFrame(marco);
        }
    }
}
