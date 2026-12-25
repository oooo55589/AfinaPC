using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace AfinaPC
{
    public sealed class FilaProceso
    {
        public Proceso P;
        public string Nombre { get; set; }
        public string Pid { get; set; }
        public string EnRam { get; set; }
        public string Privada { get; set; }
        public string Subida { get; set; }
        public string Ritmo { get; set; }
        public string Nota { get; set; }

        public FilaProceso(Proceso p, Fuga f)
        {
            P = p;
            Nombre = p.Nombre;
            Pid = p.Id.ToString();
            EnRam = Texto.Tamano(p.EnRam);
            Privada = Texto.Tamano(p.Privada);
            Nota = Procesos.Protegido(p) ? "Protegido, no se toca" : "";
            if (f == null) return;
            Subida = "+" + Texto.Tamano(f.Crecimiento);
            Ritmo = Texto.Tamano((long)f.BytesPorMinuto) + "/min";
        }
    }

    public sealed class FilaJuego
    {
        public string Ruta { get; set; }
        public string Nombre { get; set; }
        public string Grafica { get; set; }
    }

    public sealed class Ventana
    {
        public readonly Window W;
        readonly IAjustes ajustes;
        readonly List<Categoria> categorias;
        readonly Func<List<Proceso>> leerProcesos;
        readonly GestorPerfiles perfiles;
        readonly string archivoJuegos;
        readonly DetectorFugas detector = new DetectorFugas();
        readonly DispatcherTimer reloj = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        readonly Dictionary<Categoria, List<Archivo>> analisis = new Dictionary<Categoria, List<Archivo>>();
        readonly Dictionary<Categoria, TextBlock> tamanos = new Dictionary<Categoria, TextBlock>();
        List<string> juegos = new List<string>();
        List<Proceso> procesos = new List<Proceso>();
        bool ocupado, leyendo, cargandoAjustes;

        T C<T>(string nombre) where T : class { return (T)W.FindName(nombre); }
        void Decir(string texto) { C<TextBlock>("Mensaje").Text = texto; }
        void Decir(string texto, IEnumerable<string> avisos) { Decir(string.Join(Environment.NewLine, new[] { texto }.Concat(avisos))); }

        public Ventana(IAjustes ajustes, List<Categoria> categorias, Func<List<Proceso>> leerProcesos, string carpetaDatos, bool soloLimpieza)
        {
            using (var xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Ventana.xaml")) W = (Window)XamlReader.Load(xaml);
            this.ajustes = ajustes;
            this.categorias = categorias;
            this.leerProcesos = leerProcesos;

            PintarCategorias();
            Pulsar("Analizar", Analizar);
            Pulsar("Borrar", Borrar);

            if (soloLimpieza)
            {
                W.Title = "AfinaPC (administrador): temporales de Windows";
                foreach (TabItem t in C<TabControl>("Pestanas").Items) if (t.Name != "TabLimpieza") t.Visibility = Visibility.Collapsed;
                C<TabControl>("Pestanas").SelectedItem = C<TabItem>("TabLimpieza");
                C<Button>("Papelera").Visibility = C<Button>("LimpiezaAdmin").Visibility = Visibility.Collapsed;
                return;
            }

            perfiles = new GestorPerfiles(ajustes, carpetaDatos);
            archivoJuegos = Path.Combine(carpetaDatos, "juegos.txt");
            if (File.Exists(archivoJuegos)) juegos = File.ReadAllLines(archivoJuegos).Where(l => l != "").ToList();

            Pulsar("AplicarNormal", () => Aplicar(Perfil.Normal));
            Pulsar("AplicarGaming", () => Aplicar(Perfil.Gaming));
            Pulsar("AplicarCompetitivo", () => Aplicar(Perfil.Competitivo));
            Pulsar("Restaurar", Restaurar);
            Pulsar("Papelera", VaciarPapelera);
            Pulsar("LimpiezaAdmin", AbrirComoAdministrador);
            Pulsar("LiberarRam", () => LiberarRam(null));
            Pulsar("LiberarUno", () => ConElegido("ProcesosRam", LiberarRam));
            Pulsar("CerrarRam", () => ConElegido("ProcesosRam", p => Cerrar(p, false)));
            Pulsar("CerrarFuga", () => ConElegido("ProcesosFuga", p => Cerrar(p, false)));
            Pulsar("ReiniciarFuga", () => ConElegido("ProcesosFuga", p => Cerrar(p, true)));
            Pulsar("AnadirJuego", AnadirJuego);
            Pulsar("QuitarJuego", () => ConJuego(QuitarJuego));
            Pulsar("GpuPotente", () => ConJuego(j => PonerGpu(j, "2")));
            Pulsar("GpuAhorro", () => ConJuego(j => PonerGpu(j, "1")));
            Pulsar("GpuAuto", () => ConJuego(j => PonerGpu(j, null)));
            Pulsar("PrioridadNormal", () => ConJuego(j => PonerPrioridad(j, "Normal")));
            Pulsar("PrioridadMedia", () => ConJuego(j => PonerPrioridad(j, "Superior a la normal")));
            Pulsar("PrioridadAlta", () => ConJuego(j => PonerPrioridad(j, "Alta")));
            Pulsar("AbrirGraficos", () => { using (Process.Start("ms-settings:display-advancedgraphics")) { } return Task.FromResult(0); });

            Casilla("ModoJuego", "juego.modo");
            Casilla("Captura", "captura.juegos");
            Casilla("Transparencia", "efectos.transparencia");
            Casilla("Animaciones", "efectos.animaciones");
            Modo("ModoRendimiento", Energia.ModoRendimiento);
            Modo("ModoEquilibrado", Energia.ModoEquilibrado);
            Modo("ModoEficiencia", Energia.ModoEficiencia);

            PintarPerfil();
            PintarAjustes();
            PintarMemoria();
            if (perfiles.Aviso != null) Decir(perfiles.Aviso);
            else if (perfiles.Estado != null) Decir("El perfil " + perfiles.Estado.Perfil + " sigue aplicado desde la última vez. Puedes restaurar cómo estaba en la pestaña Perfiles.");

            reloj.Tick += (s, e) => Vigilar();
            W.Activated += (s, e) => { if (!ocupado) PintarAjustes(); };
            W.Loaded += (s, e) => { reloj.Start(); Vigilar(); LeerEquipo(); };
            W.Closed += (s, e) => reloj.Stop();
        }

        // Ejecuta la acción de un botón: una cada vez y sin que un error cierre la app.
        void Pulsar(string boton, Func<Task> accion)
        {
            C<Button>(boton).Click += async (s, e) =>
            {
                if (ocupado) return;
                ocupado = true;
                C<TabControl>("Pestanas").IsEnabled = false;
                try { await accion(); }
                catch (Exception x) { Decir("No se pudo completar: " + x.Message); }
                finally
                {
                    ocupado = false;
                    C<TabControl>("Pestanas").IsEnabled = true;
                }
                if (perfiles != null) Vigilar();
            };
        }

        bool Confirmar(string pregunta)
        {
            return MessageBox.Show(W, pregunta, "AfinaPC", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        // ---------- Perfiles ----------
        async Task Aplicar(Perfil perfil)
        {
            Decir("Aplicando " + perfil + "…");
            var lista = juegos.ToList();
            var avisos = await Task.Run(() => perfiles.Aplicar(perfil, lista));
            PintarPerfil();
            PintarAjustes();
            Decir(perfiles.Estado != null && perfiles.Estado.Perfil == perfil
                ? "Perfil " + perfil + " aplicado. Para deshacerlo, usa «Restaurar como estaba»."
                : "No se ha aplicado " + perfil + ".", avisos);
        }

        async Task Restaurar()
        {
            var avisos = await Task.Run(() => perfiles.Restaurar());
            PintarPerfil();
            PintarAjustes();
            Decir(perfiles.Estado == null ? "Restaurado." : "Quedan ajustes por restaurar. Vuelve a intentarlo.", avisos);
        }

        void PintarPerfil()
        {
            var e = perfiles.Estado;
            C<Button>("Restaurar").IsEnabled = e != null;
            C<TextBlock>("PerfilActivo").Text = e == null ? "Ningún perfil aplicado" : "Perfil aplicado: " + e.Perfil;
            C<TextBlock>("PerfilCambios").Text = e == null ? "Tus ajustes de Windows están tal como los tenías."
                : e.Cambios.Count == 0 ? "No ha hecho falta cambiar nada: tu equipo ya estaba así."
                : "Ha cambiado: " + string.Join(", ", e.Cambios.Select(c => GestorPerfiles.Describir(c.Id)).Distinct()) + ".";
            foreach (var p in new[] { Perfil.Normal, Perfil.Gaming, Perfil.Competitivo })
                C<Button>("Aplicar" + p).Style = (Style)W.FindResource(e != null && e.Perfil == p ? (object)"Principal" : typeof(Button));
        }

        // ---------- Limpieza ----------
        void PintarCategorias()
        {
            foreach (var c in categorias)
            {
                var cat = c;
                var tamano = new TextBlock { Foreground = Brushes.DimGray };
                tamanos[c] = tamano;
                var casilla = new CheckBox { Content = c.Nombre, IsChecked = c.Marcada, FontWeight = FontWeights.SemiBold };
                casilla.Click += (s, e) => { cat.Marcada = casilla.IsChecked == true; PintarArchivos(); };
                var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 12) };
                panel.Children.Add(casilla);
                panel.Children.Add(new TextBlock { Text = c.Explicacion, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)new BrushConverter().ConvertFrom("#4D5968") });
                panel.Children.Add(tamano);
                C<StackPanel>("Categorias").Children.Add(panel);
            }
        }

        List<Archivo> Marcados()
        {
            return analisis.Where(a => a.Key.Marcada).SelectMany(a => a.Value).OrderByDescending(a => a.Tamano).ToList();
        }

        void PintarArchivos()
        {
            var lista = Marcados();
            C<ListView>("Archivos").ItemsSource = lista;
            C<Button>("Borrar").IsEnabled = lista.Count > 0;
            C<Button>("Borrar").Content = lista.Count == 0 ? "Borrar lo marcado…" : "Borrar lo marcado (" + Texto.Tamano(lista.Sum(a => a.Tamano)) + ")…";
        }

        async Task Analizar()
        {
            Decir("Analizando…");
            analisis.Clear();
            foreach (var c in categorias)
            {
                var cat = c;
                var lista = await Task.Run(() => Limpieza.Analizar(cat, DateTime.UtcNow));
                analisis[c] = lista;
                tamanos[c].Text = lista.Count == 0 ? "Nada que borrar" : lista.Count.ToString("N0") + " archivos, " + Texto.Tamano(lista.Sum(a => a.Tamano));
            }
            PintarArchivos();
            Decir("Análisis terminado. Aún no se ha borrado nada: revisa la lista.");
        }

        async Task Borrar()
        {
            foreach (var c in categorias.Where(c => c.Marcada && c.Programa != null && analisis.ContainsKey(c) && analisis[c].Count > 0))
                if (Process.GetProcessesByName(c.Programa).Length > 0)
                {
                    Decir("Cierra el navegador o desmarca «" + c.Nombre + "». No se ha borrado nada.");
                    return;
                }
            var lista = Marcados();
            if (!Confirmar("Se van a borrar " + lista.Count.ToString("N0") + " archivos (" + Texto.Tamano(lista.Sum(a => a.Tamano)) + ").\n\nNo van a la papelera: no se pueden recuperar.\n\n¿Borrarlos?")) { Decir("No se ha borrado nada."); return; }
            Decir("Borrando…");
            var r = await Task.Run(() => Limpieza.Borrar(lista));
            await Analizar();
            Decir("Borrados " + r.Borrados.ToString("N0") + " archivos (" + Texto.Tamano(r.Bytes) + "). Saltados " + r.Saltados.ToString("N0") + " por estar en uso, protegidos o haber cambiado.");
        }

        async Task VaciarPapelera()
        {
            long bytes, elementos;
            Nativo.Papelera(out bytes, out elementos);
            if (elementos == 0) { Decir("La papelera ya está vacía."); return; }
            if (!Confirmar("La papelera tiene " + elementos.ToString("N0") + " elementos (" + Texto.Tamano(bytes) + "), contando todos los discos.\n\nPuede haber archivos tuyos y no se pueden recuperar.\n\n¿Vaciarla?")) { Decir("La papelera sigue como estaba."); return; }
            await Task.Run(() => Nativo.VaciarPapelera());
            Decir("Papelera vaciada: " + Texto.Tamano(bytes) + ".");
        }

        Task AbrirComoAdministrador()
        {
            try
            {
                using (Process.Start(new ProcessStartInfo(Assembly.GetEntryAssembly().Location, App.ArgumentoAdmin) { Verb = "runas", UseShellExecute = true })) { }
                Decir("Se ha abierto otra ventana, con permiso de administrador, solo para esta limpieza.");
            }
            catch (Win32Exception e)
            {
                if (e.NativeErrorCode != 1223) throw; // 1223: el usuario dijo que no
                Decir("Sin permiso de administrador no se pueden limpiar los temporales de Windows.");
            }
            return Task.FromResult(0);
        }

        // ---------- Memoria y fugas ----------
        async void Vigilar()
        {
            if (ocupado || leyendo) return;
            leyendo = true;
            try
            {
                var lista = await Task.Run(leerProcesos);
                if (ocupado) return;
                procesos = lista;
                detector.Anotar(DateTime.UtcNow, lista);
                var avisos = perfiles.PriorizarJuegos(lista, juegos);
                if (avisos.Count > 0) { Decir("Juego detectado.", avisos); PintarPerfil(); }
                PintarMemoria();
                Rellenar("ProcesosRam", lista.OrderByDescending(p => p.EnRam).Take(40).Select(p => new FilaProceso(p, null)).ToList());
                PintarFugas(detector.Buscar(lista));
            }
            catch (Exception e) { Decir("No se pudieron leer los procesos: " + e.Message); }
            finally { leyendo = false; }
        }

        public void PintarFugas(List<Fuga> fugas)
        {
            Rellenar("ProcesosFuga", fugas.Select(f => new FilaProceso(f.Proceso, f)).ToList());
            var falta = DetectorFugas.Minimo - (DateTime.UtcNow - detector.Desde);
            C<TextBlock>("FugasTexto").Text = fugas.Count > 0 ? "Posibles fugas: " + fugas.Count
                : falta > TimeSpan.Zero ? "Vigilando. Primeros resultados en unos " + Math.Ceiling(falta.TotalMinutes) + " min; deja la app abierta."
                : "Vigilando. Ningún programa tiene un consumo que suba sin parar.";
        }

        void Rellenar(string lista, List<FilaProceso> filas)
        {
            var l = C<ListView>(lista);
            var antes = l.SelectedItem as FilaProceso;
            l.ItemsSource = filas;
            if (antes != null) l.SelectedItem = filas.FirstOrDefault(f => f.P.Id == antes.P.Id && f.P.Inicio == antes.P.Inicio);
        }

        void PintarMemoria()
        {
            long total, libre;
            Nativo.Memoria(out total, out libre);
            C<ProgressBar>("RamBarra").Value = 100.0 * (total - libre) / total;
            C<TextBlock>("RamTexto").Text = "En uso: " + Texto.Tamano(total - libre) + " de " + Texto.Tamano(total) + ". Libre: " + Texto.Tamano(libre) + ".";
        }

        Task ConElegido(string lista, Func<Proceso, Task> accion)
        {
            var f = C<ListView>(lista).SelectedItem as FilaProceso;
            if (f == null) { Decir("Elige antes un programa de la lista."); return Task.FromResult(0); }
            if (Procesos.Protegido(f.P)) { Decir(f.Nombre + " está protegido: es de Windows, de otra sesión o de esta app."); return Task.FromResult(0); }
            return accion(f.P);
        }

        async Task LiberarRam(Proceso uno)
        {
            long total, antes, despues, luego;
            // Vaciar la memoria de un juego abierto le daría tirones.
            var lista = uno != null ? new List<Proceso> { uno } : procesos.Where(p => !juegos.Contains(p.Ruta, StringComparer.OrdinalIgnoreCase)).ToList();
            Nativo.Memoria(out total, out antes);
            var hechos = await Task.Run(() => Procesos.LiberarMemoria(lista));
            Nativo.Memoria(out total, out despues);
            PintarMemoria();
            var texto = "Programas: " + hechos + ". RAM libre antes: " + Texto.Tamano(antes) + ". Justo después: " + Texto.Tamano(despues) + ".";
            Decir(texto + " Midiendo otra vez en 10 segundos…");
            await Task.Delay(10000);
            Nativo.Memoria(out total, out luego);
            Decir(texto + " A los 10 segundos: " + Texto.Tamano(luego) + ".");
        }

        async Task Cerrar(Proceso p, bool reabrir)
        {
            if (reabrir && !p.SePuedeReabrir) { Decir(p.Nombre + " es de la Microsoft Store y no se puede volver a abrir desde aquí. Usa «Cerrar programa» y ábrelo tú."); return; }
            if (!Confirmar((reabrir ? "¿Reiniciar " : "¿Cerrar ") + p.Nombre + " (PID " + p.Id + ")?\n\n" + p.Ruta + "\n\nGuarda antes tu trabajo." + (reabrir ? " Se abrirá de nuevo, pero sin los archivos que tuvieras abiertos." : ""))) { Decir("No se ha cerrado nada."); return; }
            Decir("Cerrando " + p.Nombre + "…");
            if (!await Task.Run(() => Procesos.PedirCierre(p, 8000)))
            {
                if (!Confirmar(p.Nombre + " no se ha cerrado. Puede estar preguntándote si quieres guardar, o no tener ventana.\n\nSi lo fuerzas, perderás lo que no hayas guardado.\n\n¿Forzar el cierre?")) { Decir(p.Nombre + " sigue abierto."); return; }
                await Task.Run(() => Procesos.ForzarCierre(p));
            }
            if (reabrir) Procesos.Reabrir(p);
            Decir(p.Nombre + (reabrir ? " se ha reiniciado." : " se ha cerrado."));
        }

        // ---------- CPU y GPU ----------
        async void LeerEquipo()
        {
            var t = C<TextBlock>("Equipo");
            try
            {
                t.Text = await Task.Run(() =>
                {
                    var gpus = Wmi("Win32_VideoController");
                    return "Procesador: " + string.Join(", ", Wmi("Win32_Processor")) + ". Gráfica: " + string.Join(", ", gpus) + "."
                        + (gpus.Count == 1 ? " Con una sola gráfica, elegir gráfica por juego no cambia nada." : "");
                });
            }
            catch (ManagementException) { t.Text = "No se pudo leer el modelo del procesador y la gráfica."; }
        }

        static List<string> Wmi(string clase)
        {
            using (var b = new ManagementObjectSearcher("SELECT Name FROM " + clase))
            using (var r = b.Get())
                return r.Cast<ManagementObject>().Select(o => ((string)o["Name"] ?? "").Trim()).ToList();
        }

        void PintarAjustes()
        {
            cargandoAjustes = true;
            try
            {
                foreach (var x in new[] { "ModoJuego|juego.modo", "Captura|captura.juegos", "Transparencia|efectos.transparencia", "Animaciones|efectos.animaciones" })
                    C<CheckBox>(x.Split('|')[0]).IsChecked = ajustes.Leer(x.Split('|')[1]) != "0"; // sin valor: activado de fábrica
                var modo = ajustes.Leer("energia.modo");
                foreach (var x in new[] { "ModoRendimiento|" + Energia.ModoRendimiento, "ModoEquilibrado|" + Energia.ModoEquilibrado, "ModoEficiencia|" + Energia.ModoEficiencia })
                {
                    var r = C<RadioButton>(x.Split('|')[0]);
                    r.IsEnabled = modo != null;
                    r.IsChecked = modo == x.Split('|')[1];
                }
                C<TextBlock>("ModoNota").Text = modo == null ? "Tu versión de Windows no permite cambiarlo desde aquí."
                    : ajustes.Leer("energia.plan") != Energia.PlanEquilibrado ? "Tienes un plan de energía distinto de Equilibrado: puede que Windows no use este modo." : "Con batería no cambia nada.";
                PintarJuegos();
            }
            catch (Exception e) { Decir("No se pudieron leer los ajustes de Windows: " + e.Message); }
            finally { cargandoAjustes = false; }
        }

        void Casilla(string nombre, string id)
        {
            var c = C<CheckBox>(nombre);
            c.Click += (s, e) => CambiarAjuste(id, c.IsChecked == true ? "1" : "0");
        }

        void Modo(string nombre, string valor)
        {
            C<RadioButton>(nombre).Checked += (s, e) => CambiarAjuste("energia.modo", valor);
        }

        void CambiarAjuste(string id, string valor)
        {
            if (cargandoAjustes) return;
            try { ajustes.Escribir(id, valor); Decir("Cambiado " + GestorPerfiles.Describir(id) + "."); }
            catch (Exception e) { Decir("No se pudo cambiar " + GestorPerfiles.Describir(id) + ": " + e.Message); }
            PintarAjustes();
        }

        void PintarJuegos()
        {
            var l = C<ListView>("Juegos");
            var antes = l.SelectedItem as FilaJuego;
            var filas = juegos.Select(j =>
            {
                var g = ajustes.Leer("gpu:" + j);
                return new FilaJuego { Ruta = j, Nombre = Path.GetFileNameWithoutExtension(j), Grafica = g == "2" ? "La más potente" : g == "1" ? "La de ahorro" : "Decide Windows" };
            }).ToList();
            l.ItemsSource = filas;
            if (antes != null) l.SelectedItem = filas.FirstOrDefault(f => f.Ruta == antes.Ruta);
        }

        Task ConJuego(Action<string> accion)
        {
            var f = C<ListView>("Juegos").SelectedItem as FilaJuego;
            if (f == null) Decir("Elige antes un juego de la lista.");
            else accion(f.Ruta);
            return Task.FromResult(0);
        }

        Task AnadirJuego()
        {
            var d = new OpenFileDialog { Title = "Elige el archivo .exe del juego", Filter = "Programas (*.exe)|*.exe" };
            if (d.ShowDialog(W) != true) return Task.FromResult(0);
            if (!juegos.Contains(d.FileName, StringComparer.OrdinalIgnoreCase)) GuardarJuegos(juegos.Concat(new[] { d.FileName }));
            Decir("Juego añadido. " + (perfiles.Estado != null ? "Vuelve a aplicar el perfil para que use la gráfica más potente." : ""));
            return Task.FromResult(0);
        }

        void QuitarJuego(string ruta)
        {
            GuardarJuegos(juegos.Where(j => j != ruta));
            Decir("Quitado de la lista. El juego no se ha borrado.");
        }

        void GuardarJuegos(IEnumerable<string> nuevos)
        {
            var lista = nuevos.ToList();
            File.WriteAllLines(archivoJuegos, lista);
            juegos = lista;
            PintarJuegos();
        }

        void PonerGpu(string ruta, string valor)
        {
            ajustes.Escribir("gpu:" + ruta, valor);
            PintarJuegos();
            Decir("Hecho. Se notará la próxima vez que abras el juego.");
        }

        void PonerPrioridad(string ruta, string valor)
        {
            var abiertos = leerProcesos().Where(p => string.Equals(p.Ruta, ruta, StringComparison.OrdinalIgnoreCase) && !Procesos.Protegido(p)).ToList();
            foreach (var p in abiertos) ajustes.Escribir("prioridad:" + p.Id + ":" + p.Inicio, valor);
            Decir(abiertos.Count == 0 ? "Ese juego no está abierto. Ábrelo y vuelve a intentarlo." : "Prioridad cambiada: " + valor + ".");
        }
    }
}
