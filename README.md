# dotrino-autoball (nombre provisional)

Prototipo de un juego de fútbol con coches, 1 contra 1, estilo voxel. Lo que se prueba aquí es
la **red**: que el coche propio responda al instante aunque el servidor esté lejos.

## Cómo está hecho

| Carpeta | Qué es |
|---|---|
| `sim/` | La física y el protocolo, en C# puro (sin Unity). La usan el servidor y el cliente. Es también un paquete de Unity (`com.dotrino.autoball.sim`). |
| `server/` | Servidor autoritativo en .NET: UDP, 60 ticks por segundo, una foto del estado por tick a cada jugador. No necesita Unity. |
| `unity/` | Cliente en Unity 6000.6.5f1 (pipeline integrado). La escena está vacía: `Game.cs` arma el mundo al arrancar. |
| `tools/bot/` | Jugador automático por consola: prueba la red sin abrir Unity y mide el error de predicción. |
| `tests/` | Pruebas de la simulación y del protocolo. |

La física es propia y simple a propósito: la pelota es una esfera, el coche una caja girada solo
en el eje vertical y la cancha una caja con dos porterías. Así el servidor y el cliente corren
exactamente el mismo código y la predicción casi no se equivoca.

**Red.** El cliente corre unos ticks por delante del servidor con sus propias entradas (y supone que
el rival repite la última entrada conocida). Cada foto del servidor rehace la simulación desde ese
tick. El servidor le dice a cada cliente con cuántos ticks de margen llegan sus entradas (`lead`), y el
cliente acelera o frena su reloj para mantener 2–4.

## Compilar y correr

```bash
dotnet run --project tests -c Release                      # pruebas
dotnet run --project server -c Release -- --port 7777      # servidor
dotnet run --project tools/bot -c Release -- --port 7777   # un rival automático

# simular una red mala (por sentido): --lag 40 --jitter 10 --loss 2
```

Cliente (Linux; `Build.Windows` para Windows):

```bash
~/Unity/Hub/Editor/6000.6.5f1/Editor/Unity -batchmode -nographics -quit \
  -projectPath unity -executeMethod Autoball.Client.Build.Linux
./build/linux/autoball.x86_64 --server 127.0.0.1:7777
```

Controles: W/S acelerar, A/D girar, Espacio saltar (otra vez en el aire = esquivar), Shift o clic
turbo, C cambia la cámara.

## Servidor en AWS (Spot, se destruye solo)

```bash
git tag -s v0.1.0 -m v0.1.0 && git push origin v0.1.0   # la forja compila, firma y lo deja en el espejo
dotrino-env run --ns aws-admin --vault dotrino -- env -u AWS_PROFILE deploy/aws.sh up
./build/linux/autoball.x86_64 --server <ip>:7777
deploy/aws.sh status | logs | down            # (con el mismo dotrino-env delante)
```

Instancia `t4g.small` Spot en us-east-1 con UDP 7777 abierto. Baja el binario del espejo
(`dotrino-deps`, lo publica la forja con `dotrino.json`) y
comprueba su SHA-256. Se apaga, y al apagarse AWS la borra, cuando el servidor lleva 30 min sin
jugadores (`IDLE_EXIT`), a las 4 h pase lo que pase (`MAX_MINUTES`) o si falla el arranque.

## Qué falta

- Identidad Dotrino: login en un matchmaker con reto firmado y ticket de partida para el servidor.
- `@dotrino/compat`: hoy el saludo compara un entero de protocolo.
- Suavizar las correcciones en pantalla, rampas en las paredes, conducir por los muros, pads de turbo.
