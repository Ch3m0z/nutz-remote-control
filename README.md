# Nutz Remote Control

Control remoto para Windows desde el navegador del celular (red local). Sin instalar nada en el celular y sin dependencias en la PC: un solo `.exe` x86 (.NET Framework 4, incluido en Windows 10/11).

## Uso

1. Ejecuta `dist\NutzRemoteControl.exe`.
2. Escanea el código QR con la cámara del celular (misma red Wi‑Fi).
3. Listo. En el celular puedes usar “Agregar a pantalla de inicio” para tenerlo como app.

La app queda en la **bandeja del sistema** (junto al reloj). Clic en el icono → muestra el QR. Cerrar la ventana no la cierra; usa **Salir**.

## Funciones

| Pestaña | Controles |
|---|---|
| **Control** | Volumen (subir / bajar / silenciar / deslizador exacto) · Anterior / Pausa‑Reproducir / Siguiente / Detener · Pantalla completa (F11), Espacio, ← → · Brillo (subir / bajar / deslizador) · Apagar / encender pantalla |
| **Mouse y teclado** | Touchpad (1 dedo mover, toque = clic, 2 dedos = clic derecho / desplazar, doble toque y arrastrar), barra de desplazamiento, enviar texto, flechas, Esc, Tab, Enter, Inicio, Alt+Tab, Alt+F4, Win+D, F5, pestañas, zoom, Administrador de tareas |
| **Energía** | Bloquear · Suspender · Hibernar · Cerrar sesión · Reiniciar · Apagar · Apagar en X minutos / cancelar · **Suspender y despertar en X minutos** · MAC para Wake‑on‑LAN |

## Inicio con Windows

Se activa automáticamente la primera vez (casilla “Iniciar con Windows” en la ventana o en el menú de la bandeja). Arranca oculto en la bandeja.

## Reactivar Windows

Cuando la PC está suspendida/apagada el programa no puede responder (está dormido). Opciones:

- **Suspender y despertar en…**: programa un temporizador de reactivación; Windows despierta solo.
  Requiere que “Permitir temporizadores de reactivación” esté habilitado en Opciones de energía.
- **Wake‑on‑LAN**: usa una app como “Wake On Lan” en el celular con la MAC que muestra la ventana.
  Hay que activarlo en la BIOS y en Administrador de dispositivos → adaptador de red → Administración de energía.
  Funciona mejor por cable Ethernet; por Wi‑Fi la mayoría de laptops no lo soportan.
- **Hibernar** requiere que esté habilitado: `powercfg /h on` (como administrador).

## Seguridad

- El QR incluye una **clave secreta**; sin ella la API responde 401. El celular la guarda al escanear.
- **Desvincular celulares** genera una clave nueva (habrá que volver a escanear).
- Configuración en `%APPDATA%\NutzRemoteControl\config.ini` (`port`, `key`, `ip`).

## Problemas comunes

- **El celular no conecta**: acepta el aviso del Firewall de Windows la primera vez, o pulsa **Permitir en firewall** (pide permisos de administrador). Verifica que ambos estén en la misma red y que el router no tenga “aislamiento de clientes”.
- **Varias redes** (VirtualBox, VPN…): elige la correcta en la lista “Red” de la ventana.
- **Brillo N/D**: los monitores externos necesitan DDC/CI activado en su menú; algunos no lo soportan.
- **El teclado/mouse no responde en una ventana**: Windows bloquea la entrada a programas ejecutados como administrador (p. ej. Administrador de tareas) si Nutz no se ejecuta también como administrador.

## Compilar

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

Usa el `csc.exe` de .NET Framework incluido en Windows (`/platform:x86`). Genera `dist\NutzRemoteControl.exe`.

Estructura: `src\Program.cs` (inicio, config, red), `src\MainForm.cs` (ventana + bandeja), `src\Server.cs` (HTTP + API), `src\Actions.cs` (audio, brillo, energía, entrada), `src\QrCode.cs` (generador QR), `web\index.html` (interfaz del celular, embebida en el exe).

## Licencia

[MIT](LICENSE) © 2026 Ch3m0z. El generador QR está basado en el algoritmo de Project Nayuki (MIT).
