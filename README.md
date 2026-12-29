# PilaTray

La batería de tus auriculares, ratón y mando en la barra de tareas de Windows.

![Panel de PilaTray](docs/panel.png)

- El icono muestra el dispositivo con menos batería.
- Clic izquierdo: panel con todos los dispositivos.
- Aviso de Windows cuando alguno baja al 15 % o menos.
- Opción **Iniciar con Windows** en el panel y en el menú del clic derecho.
- No se conecta a internet ni recoge datos.

## Dispositivos

| Dispositivo | Conexión | Estado |
|---|---|---|
| SteelSeries Arctis Nova Pro Wireless | Base USB | Probado (12E5) |
| Razer Viper V3 Pro SE | Receptor USB | Probado (00DF) |
| Mando de Xbox | Bluetooth | Probado |
| Otros Razer inalámbricos | Receptor USB | Pueden funcionar, sin probar |
| Otros dispositivos Bluetooth | Bluetooth | Si Windows conoce su batería, sin probar |

Los Arctis informan en pasos del 12,5 %.

## Instalar

1. Descarga `PilaTray.exe` desde *Releases* y guárdalo en una carpeta fija.
2. Ábrelo. El programa no está firmado, así que Windows puede mostrar
   «Windows protegió su PC»: **Más información > Ejecutar de todas formas**.
   Si prefieres no fiarte del ejecutable, compílalo tú mismo.
3. Para verlo siempre: **Configuración > Personalización > Barra de tareas >
   Otros iconos de la bandeja del sistema > PilaTray**.

Para desinstalarlo, desmarca *Iniciar con Windows*, ciérralo y borra el archivo.

## Compilar

Usa el compilador que ya trae Windows de 64 bits. Probado en Windows 11; en
Windows 10 debería funcionar, pero no se ha probado.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

El resultado queda en `dist\PilaTray.exe`.

## Licencia

[MIT con Commons Clause](LICENSE). Puedes usarlo, modificarlo y compartirlo
gratis, pero no venderlo, ni el original ni una versión modificada cuyo valor
venga sustancialmente de PilaTray. El código es público, aunque por esa
restricción no es «open source» según la definición de la OSI.

PilaTray no está afiliado a SteelSeries, Razer ni Microsoft. Las marcas
pertenecen a sus dueños.
