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

const MENSAJES_POR_ESTADO: Record<number, string> = {
  401: "Tu sesión terminó. Vuelve a ingresar.",
  403: "No tienes permiso para realizar esta acción.",
  404: "No se encontró lo que buscabas.",
  429: "Demasiados intentos. Espera un minuto e inténtalo de nuevo.",
};

// Aviso a la sesión cuando la API responde 401 (sesión vencida o invalidada).
let alExpirar: (() => void) | null = null;
export const avisarSesionExpirada = (fn: (() => void) | null) => { alExpirar = fn; };

// La sesión es la misma cookie HttpOnly que usa la web: el sistema del teléfono la guarda y la envía sola.
async function pedir<T>(ruta: string, init?: { method?: string; body?: unknown }): Promise<T> {
  let respuesta: Response;
  try {
    respuesta = await fetch(`${URL_API}/api/v1${ruta}`, {
      method: init?.method ?? "GET",
      credentials: "include",
      headers: {
        // Obligatoria en la API para toda petición que modifica datos (defensa contra CSRF).
        "X-Requested-With": "huella-web",
        ...(init?.body !== undefined ? { "Content-Type": "application/json" } : {}),
      },
      body: init?.body !== undefined ? JSON.stringify(init.body) : undefined,
    });
  } catch {
    throw new ErrorApi(0, `No se pudo conectar con ${URL_API}. Revisa la conexión a internet o la dirección de la API.`);
  }
  if (!respuesta.ok) {
    let mensaje = MENSAJES_POR_ESTADO[respuesta.status] ?? `La API respondió con error ${respuesta.status}.`;
    try {
      const cuerpo = await respuesta.json();
      if (cuerpo?.mensaje) mensaje = cuerpo.mensaje;
    } catch {
      // sin JSON: queda el mensaje genérico
    }
    if (respuesta.status === 401 && !ruta.startsWith("/auth/login")) alExpirar?.();
    throw new ErrorApi(respuesta.status, mensaje);
  }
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
};

// Un CSV viaja como texto; un .xlsx, en base64.
export type ArchivoImportacion = { nombre: string; formato: "csv" | "xlsx"; contenido: string };
const cuerpoImportacion = (a: ArchivoImportacion, confirmar: boolean) =>
  a.formato === "xlsx"
    ? { archivo: a.nombre, formato: "xlsx", contenidoBase64: a.contenido, confirmar }
    : { archivo: a.nombre, formato: "csv", contenido: a.contenido, confirmar };
