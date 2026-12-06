import { idiomaActual, textos } from "./idioma";
import type {
  Categoria, DatosRegistro, InformeImportacion, Instalacion, Periodo, Registro, ResultadoCalculo, Resumen, Sesion, UnidadesAplicables,
} from "./tipos";

// Dirección de la API. En desarrollo, la IP del computador en la red wifi (el teléfono no ve "localhost"):
//   EXPO_PUBLIC_API_URL=http://192.168.1.20:5080   (archivo mobile/.env.local)
// y la API escuchando en la red: dotnet run --project src/HuellaCarbono.Api -- --Api:Urls=http://0.0.0.0:5080
export const URL_API = process.env.EXPO_PUBLIC_API_URL ?? "http://localhost:5080";

export class ErrorApi extends Error {
  constructor(public estado: number, mensaje: string) {
    super(mensaje);
  }
}

// Aviso a la sesión cuando la API responde 401 (sesión vencida o invalidada).
let alExpirar: (() => void) | null = null;
export const avisarSesionExpirada = (fn: (() => void) | null) => { alExpirar = fn; };

// La sesión es la misma cookie HttpOnly que usa la web: el sistema del teléfono la guarda y la envía sola.
async function llamar(ruta: string, init?: { method?: string; body?: unknown }): Promise<Response> {
  let respuesta: Response;
  try {
    respuesta = await fetch(`${URL_API}/api/v1${ruta}`, {
      method: init?.method ?? "GET",
      credentials: "include",
      headers: {
        // Obligatoria en la API para toda petición que modifica datos (defensa contra CSRF).
        "X-Requested-With": "huella-web",
        // La API todavía responde sus mensajes en español; se le informa el idioma para cuando los traduzca.
        "Accept-Language": idiomaActual(),
        ...(init?.body !== undefined ? { "Content-Type": "application/json" } : {}),
      },
      body: init?.body !== undefined ? JSON.stringify(init.body) : undefined,
    });
  } catch {
    throw new ErrorApi(0, textos().api.sinConexion(URL_API));
  }
  if (!respuesta.ok) {
    const tx = textos().api;
    let mensaje = tx.porEstado[respuesta.status] ?? tx.errorEstado(respuesta.status);
    try {
      const cuerpo = await respuesta.json();
      if (cuerpo?.mensaje) mensaje = cuerpo.mensaje;
    } catch {
      // sin JSON: queda el mensaje genérico
    }
    if (respuesta.status === 401 && !ruta.startsWith("/auth/login")) alExpirar?.();
    throw new ErrorApi(respuesta.status, mensaje);
  }
  return respuesta;
}

async function pedir<T>(ruta: string, init?: { method?: string; body?: unknown }): Promise<T> {
  const respuesta = await llamar(ruta, init);
  if (respuesta.status === 204) return undefined as T;
  return (await respuesta.json()) as T;
}

export const api = {
  login: (email: string, clave: string) => pedir<Sesion>("/auth/login", { method: "POST", body: { email, clave } }),
  yo: () => pedir<Sesion>("/auth/yo"),
  salir: () => pedir<void>("/auth/logout", { method: "POST" }),

  periodos: () => pedir<Periodo[]>("/periodos"),
  instalaciones: () => pedir<Instalacion[]>("/instalaciones"),
  categorias: () => pedir<Categoria[]>("/categorias"),
  registros: (periodo: number) => pedir<Registro[]>(`/registros?periodo=${periodo}`),
  resumen: (periodo: number) => pedir<Resumen>(`/dashboard/resumen?periodo=${periodo}`),
  unidadesAplicables: (categoria: number, instalacion: number, fecha: string) =>
    pedir<UnidadesAplicables>(`/unidades-aplicables?categoria=${categoria}&instalacion=${instalacion}&fecha=${fecha}`),

  crearRegistro: (periodoId: number, datos: DatosRegistro) =>
    pedir<{ id: number }>("/registros", { method: "POST", body: { ...datos, periodoId } }),
  editarRegistro: (id: number, datos: DatosRegistro) => pedir<void>(`/registros/${id}`, { method: "PUT", body: datos }),
  eliminarRegistro: (id: number) => pedir<{ kgDescontados: number | null }>(`/registros/${id}`, { method: "DELETE" }),
  calcular: (periodo: number) => pedir<ResultadoCalculo>(`/periodos/${periodo}/calcular`, { method: "POST" }),

  // Importación en dos pasos, igual que la web: validar (no guarda nada) y luego importar (todo o nada).
  validarImportacion: (periodo: number, archivo: ArchivoImportacion) =>
    pedir<InformeImportacion>(`/periodos/${periodo}/importar`, { method: "POST", body: cuerpoImportacion(archivo, false) }),
  importar: (periodo: number, archivo: ArchivoImportacion) =>
    pedir<{ loteId: number; creados: number }>(`/periodos/${periodo}/importar`,
      { method: "POST", body: cuerpoImportacion(archivo, true) }),

  informe: pedirInforme,
};

// Informe del período en Excel o PDF (el mismo de la web), con el nombre de archivo que propone la API.
export type FormatoInforme = "pdf" | "xlsx";
async function pedirInforme(periodo: number, formato: FormatoInforme): Promise<{ bytes: Uint8Array; nombre: string }> {
  const respuesta = await llamar(`/periodos/${periodo}/exportar?formato=${formato}`);
  return { bytes: new Uint8Array(await respuesta.arrayBuffer()), nombre: nombreDescarga(respuesta, `inventario-emisiones.${formato}`) };
}

// filename* (RFC 5987, admite tildes) antes que filename.
function nombreDescarga(respuesta: Response, porDefecto: string): string {
  const disposicion = respuesta.headers.get("Content-Disposition") ?? "";
  const extendido = /filename\*=(?:UTF-8'')?([^;]+)/i.exec(disposicion)?.[1];
  if (extendido) {
    try { return decodeURIComponent(extendido.trim().replace(/^"|"$/g, "")); } catch { /* mal codificado: se usa filename */ }
  }
  return /filename="?([^";]+)"?/i.exec(disposicion)?.[1]?.trim() || porDefecto;
}

// Un CSV viaja como texto; un .xlsx, en base64.
export type ArchivoImportacion = { nombre: string; formato: "csv" | "xlsx"; contenido: string };
const cuerpoImportacion = (a: ArchivoImportacion, confirmar: boolean) =>
  a.formato === "xlsx"
    ? { archivo: a.nombre, formato: "xlsx", contenidoBase64: a.contenido, confirmar }
    : { archivo: a.nombre, formato: "csv", contenido: a.contenido, confirmar };
