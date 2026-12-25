# AfinaPC

App de escritorio para Windows que limpia archivos basura, vigila la memoria y cambia ajustes de rendimiento con perfiles. Es un solo `.exe` de unos 100 KB, sin instalador, y no se conecta a internet.

![Perfiles](docs/perfiles.png)

## Qué puedes esperar

AfinaPC usa opciones que ya tiene Windows. No hace overclock, no instala drivers y no promete un porcentaje de mejora: depende de tu equipo y de cómo lo tengas ahora. Si ya está bien ajustado, puede que no notes nada.

## Instalación

1. Descarga `AfinaPC.exe` desde la página de *Releases* del repositorio.
2. Ábrelo. No hay que instalar nada.

Necesita Windows 10 u 11 de 64 bits con .NET Framework 4.8, que ya viene en Windows 11 y en las versiones recientes de Windows 10. Por ahora solo se ha probado en Windows 11.

El programa no está firmado, así que Windows SmartScreen puede avisar al abrirlo. En cada release está el SHA-256 del archivo para comprobar la descarga. También puedes [compilarlo tú](#compilar).

## Uso

### Perfiles

| | Normal | Gaming | Competitivo |
|---|---|---|---|
| Energía | Equilibrada | Máximo rendimiento | Máximo rendimiento |
| Modo de juego de Windows | Como lo tenías | Activado | Activado |
| Gráfica para tus juegos | Como la tenías | La más potente | La más potente |
| Prioridad de tus juegos | Normal | Superior a la normal | Alta |
| Grabación de Xbox Game Bar | Como la tenías | Como la tenías | Desactivada |
| Transparencias y animaciones | Como las tenías | Como las tenías | Desactivadas |

- «Tus juegos» son los `.exe` que añadas en la pestaña **CPU y GPU**.
- Antes de cambiar nada se guarda cómo estaba todo en `%LOCALAPPDATA%\AfinaPC`. **Restaurar como estaba** lo deshace, también si la app se cerró a mitad.
- Si cambias a mano un ajuste después de aplicar el perfil, al restaurar se respeta tu cambio.
- La prioridad solo se cambia mientras AfinaPC está abierta y se pierde al cerrar el juego.
- El modo de energía se aplica con el equipo enchufado. Si usas un plan de energía propio o del fabricante, Gaming y Competitivo lo respetan.

### Limpieza

![Limpieza](docs/limpieza.png)

Pulsa **Analizar**, revisa la lista y después **Borrar lo marcado**. Pide confirmación antes de borrar.

| Categoría | Qué borra | Marcada al abrir |
|---|---|---|
| Temporales de programas | Tu carpeta `Temp`, solo archivos de más de 7 días | Sí |
| Informes de errores | Volcados e informes de Windows | Sí |
| Caché de gráficos | Shaders de DirectX, NVIDIA y AMD | No |
| Caché de navegadores | Chrome, Edge, Brave y Firefox, con el navegador cerrado | No |
| Papelera | Todo su contenido, con un botón aparte | – |
| Temporales de Windows | `Windows\Temp` e informes del sistema, con permiso de administrador | – |

No entra en documentos ni descargas, no sigue enlaces a otras carpetas y se salta los archivos en uso o que hayan cambiado desde el análisis. Las carpetas vacías se quedan.

### Memoria RAM

![Memoria RAM](docs/ram.png)

**Liberar RAM** pide a tus programas que suelten la memoria que no usan en ese momento y muestra la RAM libre antes, justo después y a los 10 segundos. Windows puede volver a cargarla enseguida, y los programas pueden ir lentos unos segundos. Tus juegos se quedan fuera para no provocar tirones. Para bajar el consumo de verdad, cierra lo que no uses.

### Fugas de memoria

![Fugas de memoria](docs/fugas.png)

Una fuga (*memory leak*) es un fallo dentro de un programa, y **solo quien lo hizo puede arreglarlo**. AfinaPC avisa cuando la memoria de un programa sube sin parar durante al menos 5 minutos, y te deja cerrarlo o reiniciarlo para recuperarla. Puede equivocarse: un programa que está cargando algo grande también sube.

Los procesos de Windows, de otros usuarios y de otras sesiones están protegidos y no se pueden cerrar desde aquí.

### CPU y GPU

![CPU y GPU](docs/cpugpu.png)

Los mismos ajustes de los perfiles, uno a uno. Elegir gráfica por juego solo sirve si el equipo tiene más de una. La programación de GPU acelerada por hardware se cambia en Windows y necesita reiniciar; el botón te lleva allí.

## Riesgos y límites

- Lo que borra la limpieza **no va a la papelera** y no se puede recuperar.
- Forzar el cierre de un programa pierde lo que no hayas guardado.
- El máximo rendimiento gasta más energía y da más calor.
- La prioridad alta puede hacer más lento lo que tengas abierto detrás del juego. Algunos sistemas antitrampas no dejan cambiarla.
- AfinaPC no desactiva Defender, el firewall, Windows Update ni otras protecciones.
- Pulsa **Restaurar como estaba** antes de borrar la app si tienes un perfil aplicado.
- Para el modo de energía se usa una función de Windows (`PowerSetUserConfiguredACPowerMode`) con poca documentación pública. Donde no existe, se usa el plan «Alto rendimiento» si está disponible.

## Compilar

No hace falta instalar nada: se usa el compilador de C# que trae Windows.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Test
```

El ejecutable queda en `dist\AfinaPC.exe`. Los tests usan carpetas temporales, un proceso propio y ajustes simulados: no limpian ni cambian tu equipo.

Las capturas son de la app real con datos de ejemplo. Se regeneran con `.\dist\Tests.exe capturas docs`.

## Publicar una versión

1. Cambia el número en `src/App.cs` y añade los cambios a `CHANGELOG.md`.
2. Crea y sube el tag: `git tag v1.0.0` y `git push origin v1.0.0`.

GitHub Actions compila, pasa los tests y crea la release con el ejecutable.

## Licencia

[MIT](LICENSE)
