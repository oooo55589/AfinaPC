using System;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;

[assembly: AssemblyTitle("AfinaPC")]
[assembly: AssemblyProduct("AfinaPC")]
[assembly: AssemblyDescription("Limpieza, memoria y perfiles de rendimiento para Windows")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace AfinaPC
{
    public static class App
    {
        public const string ArgumentoAdmin = "--limpieza-admin";

        [STAThread]
        public static void Main(string[] args)
        {
            var admin = args.Length == 1 && args[0] == ArgumentoAdmin;
            bool primera;
            using (new Mutex(true, admin ? "AfinaPC-admin" : "AfinaPC", out primera))
            {
                if (!primera) { MessageBox.Show("AfinaPC ya está abierta.", "AfinaPC"); return; }
                try
                {
                    var app = new Application();
                    app.DispatcherUnhandledException += (s, e) =>
                    {
                        MessageBox.Show("Ha ocurrido un error: " + e.Exception.Message, "AfinaPC");
                        e.Handled = true;
                    };
                    var datos = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AfinaPC");
                    app.Run(new Ventana(new Sistema(), admin ? Limpieza.DeWindows() : Limpieza.DelUsuario(), Procesos.Leer, datos, admin).W);
                }
                catch (Exception e) { MessageBox.Show("AfinaPC no se ha podido abrir: " + e.Message, "AfinaPC"); }
            }
        }
    }
}
