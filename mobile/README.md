# Huella Carbono · app móvil (iOS y Android)

App para el trabajo de terreno: ingresar con la misma cuenta de la web, ver el inventario del período
(total y desglose por alcance), agregar, editar o eliminar registros de actividad, importar Excel o CSV y
descargar el informe del período en PDF o Excel (menú ☰). Usa la misma API que la web; lo demás (factores,
instalaciones, usuarios, historial, cierre) sigue en la versión web.

El informe descargado es el mismo de la web. Se abre la hoja de compartir del sistema para abrirlo, guardarlo en
Archivos o Drive, o enviarlo (usa `expo-sharing`; en un build nativo existente hay que reconstruir la app).

Hecha con Expo (SDK 58) y Expo Router. Las pantallas están en `src/app/`.

## Requisitos
- Node.js 20 o superior
- En el teléfono, la app **Expo Go** (App Store / Google Play) para desarrollo
- La API corriendo y accesible desde la red del teléfono

## Ejecutar en desarrollo

**1. API escuchando en la red** (por defecto solo escucha en el propio computador):
```bash
dotnet run --project src/HuellaCarbono.Api -- --Api:Urls=http://0.0.0.0:5080
```

**2. Dirección de la API para la app:**
```bash
cd mobile
cp .env.example .env.local      # y pon la IP de tu computador (macOS: ipconfig getifaddr en0)
npm install
```
En el simulador de iOS basta `localhost` (sin `.env.local`).

**3. Iniciar:**
```bash
npx expo start          # escanea el QR con la cámara (iOS) o con Expo Go (Android)
npx expo start --ios    # simulador de iOS (requiere Xcode)
```

Usuario demo (solo desarrollo): `demo@local` / `Demo-huella-2025`.

## Comprobaciones
```bash
npm run typecheck
npx expo-doctor
```

## Idiomas
Español y coreano. Por defecto la app sigue el idioma del teléfono (si no es uno de esos, español); en el
menú (☰ → Idioma) se puede fijar otro. Los textos están en `src/lib/i18n/`: `es.ts` es la referencia y
`ko.ts` debe tener las mismas claves (el typecheck avisa si falta alguna). Para agregar un idioma: crear
`src/lib/i18n/<código>.ts`, sumarlo en `src/lib/idioma.ts` y en `supportedLocales` de `app.json`.

Los mensajes de error que envía la API, y los nombres de categorías e instalaciones, siguen en español:
vienen del servidor. La app ya envía `Accept-Language` en cada petición.

## Sesión
La app usa la misma sesión que la web: una cookie HttpOnly que el sistema del teléfono guarda y envía sola,
y la cabecera `X-Requested-With: huella-web` en cada petición. No hay tokens guardados en el código de la app.
Una cuenta con contraseña temporal debe cambiarla primero en la web.

## Publicar en las tiendas (pendiente)
Falta definir el identificador de la app (`ios.bundleIdentifier` y `android.package` en `app.json`), los íconos,
la URL de la API de producción (HTTPS: Android y iOS bloquean HTTP fuera de desarrollo) y las cuentas de
Apple Developer y Google Play. Con eso, se compila con EAS: `npx eas-cli@latest build`.
