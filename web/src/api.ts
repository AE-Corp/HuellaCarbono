import type {
  Categoria, ConexionHerramienta, DatosLectura, EstadoConexionDetalle, LlaveNueva, PruebaLectura, SolicitudSincronizacion, Reglas, DatosReglaProveedor, DatosReglaInstalacion, ResultadoPrueba, DatosInstalacion, InformeImportacion, DiagnosticoCierre, EdicionRegistro, EdicionUsuario, EstadoRegistro, FactorEmision, FiltroAuditoria, Instalacion,
  NuevaCuenta, NuevoFactor, NuevoRegistro, NuevoUsuario, PaginaAuditoria, Periodo, Registro,
  ComparacionAnioBase, Evidencia, MetaReduccion, Metas, PanelCategorias, PanelInstalaciones, ResultadoCalculo, Resumen, SerieMensual, Sesion, Trazabilidad, UnidadesAplicables, UsuarioOrg, FiltroEntregas, ListaEntregas,
} from "./tipos";
import { idioma, t } from "./i18n";

export class ErrorApi extends Error {
  constructor(public estado: number, mensaje: string) {
    super(mensaje);
  }
}

const MENSAJES_POR_ESTADO: Record<number, string> = {
  401: t("Tu sesión terminó. Vuelve a ingresar."),
  403: t("No tienes permiso para realizar esta acción."),
  404: t("No se encontró lo que buscabas."),
  429: t("Demasiados intentos. Espera un minuto e inténtalo de nuevo."),
};

// Hace la petición y convierte cualquier respuesta de error en ErrorApi.
async function llamar(url: string, init?: RequestInit): Promise<Response> {
  let respuesta: Response;
  try {
    // La cabecera es obligatoria en la API para toda petición que modifica datos (defensa contra CSRF).
    respuesta = await fetch(url, {
      ...init,
      headers: { "X-Requested-With": "huella-web", "Accept-Language": idioma, ...(init?.headers as Record<string, string> | undefined) },
    });
  } catch {
    throw new ErrorApi(0, t("No se pudo conectar con la API."));
  }
  if (!respuesta.ok) {
    let mensaje = MENSAJES_POR_ESTADO[respuesta.status] ?? t("La API respondió con error {estado}.", { estado: respuesta.status });
    try {
      const cuerpo = await respuesta.json();
      if (cuerpo?.mensaje) mensaje = cuerpo.mensaje;
    } catch {
      // la respuesta no traía JSON: se deja el mensaje genérico
    }
    // Una sesión vencida o invalidada devuelve 401: se avisa a la aplicación para volver al ingreso.
    if (respuesta.status === 401 && !url.endsWith("/auth/login")) {
      window.dispatchEvent(new Event("sesion-expirada"));
    }
    throw new ErrorApi(respuesta.status, mensaje);
  }
  return respuesta;
}

async function pedir<T>(url: string, init?: RequestInit): Promise<T> {
  const respuesta = await llamar(url, init);
  if (respuesta.status === 204) return undefined as T;
  return (await respuesta.json()) as T;
}

export type FormatoExportacion = "xlsx" | "pdf";

// Descarga un archivo y devuelve su contenido con el nombre que propone la API.
async function pedirArchivo(url: string, nombrePorDefecto: string): Promise<{ archivo: Blob; nombre: string }> {
  const respuesta = await llamar(url);
  const disposicion = respuesta.headers.get("Content-Disposition") ?? "";
  const nombre = /filename="?([^";]+)"?/i.exec(disposicion)?.[1] ?? nombrePorDefecto;
  return { archivo: await respuesta.blob(), nombre };
}

const json = { "Content-Type": "application/json" };
const enviar = (metodo: string, cuerpo: unknown): RequestInit => ({
  method: metodo,
  headers: json,
  body: JSON.stringify(cuerpo),
});

// Un CSV viaja como texto; un .xlsx, en base64.
export type ArchivoImportacion = { nombre: string; formato: "csv" | "xlsx"; contenido: string };
const cuerpoImportacion = (a: ArchivoImportacion, confirmar: boolean) =>
  a.formato === "xlsx"
    ? { archivo: a.nombre, formato: "xlsx", contenidoBase64: a.contenido, confirmar }
    : { archivo: a.nombre, formato: "csv", contenido: a.contenido, confirmar };

export const api = {
  // Sesión
  yo: () => pedir<Sesion>("/api/v1/auth/yo"),
  login: (email: string, clave: string) => pedir<Sesion>("/api/v1/auth/login", enviar("POST", { email, clave })),
  registro: (datos: NuevaCuenta) => pedir<Sesion>("/api/v1/auth/registro", enviar("POST", datos)),
  salir: () => pedir<void>("/api/v1/auth/logout", { method: "POST" }),
  cambiarClave: (claveActual: string, claveNueva: string) =>
    pedir<Sesion>("/api/v1/auth/cambiar-clave", enviar("POST", { claveActual, claveNueva })),

  // Organización (administradores). El logo viaja en base64, sin el prefijo "data:…;base64,".
  editarOrganizacion: (nombre: string) => pedir<void>("/api/v1/organizacion", enviar("PUT", { nombre })),
  subirLogo: (contenidoBase64: string) => pedir<void>("/api/v1/organizacion/logo", enviar("PUT", { contenidoBase64 })),
  quitarLogo: () => pedir<void>("/api/v1/organizacion/logo", { method: "DELETE" }),

  // Usuarios de la organización (administradores)
  usuarios: () => pedir<UsuarioOrg[]>("/api/v1/usuarios"),
  crearUsuario: (datos: NuevoUsuario) => pedir<{ id: number }>("/api/v1/usuarios", enviar("POST", datos)),
  editarUsuario: (id: number, datos: EdicionUsuario) => pedir<void>(`/api/v1/usuarios/${id}`, enviar("PUT", datos)),
  restablecerClave: (id: number, clave: string) =>
    pedir<void>(`/api/v1/usuarios/${id}/restablecer-clave`, enviar("POST", { clave })),

  // Instalaciones (administradores)
  crearInstalacion: (datos: DatosInstalacion) =>
    pedir<{ id: number }>("/api/v1/instalaciones", enviar("POST", datos)),
  editarInstalacion: (id: number, datos: DatosInstalacion) =>
    pedir<{ calculosAnulados: number }>(`/api/v1/instalaciones/${id}`, enviar("PUT", datos)),
  eliminarInstalacion: (id: number) => pedir<void>(`/api/v1/instalaciones/${id}`, { method: "DELETE" }),

  // Factores de emisión (administradores): catálogo común + propios de la organización
  factores: () => pedir<FactorEmision[]>("/api/v1/factores"),
  crearFactor: (datos: NuevoFactor) => pedir<{ id: number }>("/api/v1/factores", enviar("POST", datos)),
  editarFactor: (id: number, datos: NuevoFactor) =>
    pedir<{ calculosAnulados: number }>(`/api/v1/factores/${id}`, enviar("PUT", datos)),
  eliminarFactor: (id: number) =>
    pedir<{ calculosAnulados: number }>(`/api/v1/factores/${id}`, { method: "DELETE" }),

  // Inventario
  periodos: () => pedir<Periodo[]>("/api/v1/periodos"),
  crearPeriodo: (anio: number) => pedir<Periodo>("/api/v1/periodos", enviar("POST", { anio })),
  instalaciones: () => pedir<Instalacion[]>("/api/v1/instalaciones"),

  // Conexiones con herramientas externas (solo administradores)
  conexiones: () => pedir<ConexionHerramienta[]>("/api/v1/conexiones"),
  crearConexion: (nombre: string) => pedir<LlaveNueva>("/api/v1/conexiones", enviar("POST", { nombre })),
  renombrarConexion: (id: number, nombre: string) =>
    pedir<{ id: number; nombre: string }>(`/api/v1/conexiones/${id}`, enviar("PUT", { nombre })),
  rotarConexion: (id: number) => pedir<LlaveNueva>(`/api/v1/conexiones/${id}/rotar`, { method: "POST" }),
  revocarConexion: (id: number) => pedir<void>(`/api/v1/conexiones/${id}/revocar`, { method: "POST" }),
  estadoConexion: (id: number) => pedir<EstadoConexionDetalle>(`/api/v1/conexiones/${id}/estado`),
  crearConexionLectura: (nombre: string, lectura: DatosLectura) =>
    pedir<{ id: number; nombre: string; tipo: "lectura" }>("/api/v1/conexiones", enviar("POST", { nombre, tipo: "lectura", lectura })),
  probarLectura: (datos: DatosLectura) => pedir<PruebaLectura>("/api/v1/conexiones/probar-lectura", enviar("POST", datos)),
  editarLectura: (id: number, datos: DatosLectura) => pedir<{ id: number }>(`/api/v1/conexiones/${id}/lectura`, enviar("PUT", datos)),
  entregas: (f: { conexion?: number | null; estado?: FiltroEntregas | null; buscar?: string; pagina?: number; tamano?: number }) => {
    const q = new URLSearchParams();
    if (f.conexion) q.set("conexion", String(f.conexion));
    if (f.estado) q.set("estado", f.estado);
    if (f.buscar?.trim()) q.set("buscar", f.buscar.trim());
    if (f.pagina) q.set("pagina", String(f.pagina));
    if (f.tamano) q.set("tamano", String(f.tamano));
    return pedir<ListaEntregas>(`/api/v1/entregas?${q}`);
  },
  diagnosticoEntrega: (id: number) => pedir<ResultadoPrueba>(`/api/v1/entregas/${id}/diagnostico`),
  descargarEntrega: (id: number, nombre: string) => pedirArchivo(`/api/v1/entregas/${id}/archivo`, nombre),
  reprocesarFacturas: () => pedir<{ reintentados: number }>("/api/v1/conexiones/reprocesar-facturas", { method: "POST" }),
  sincronizarConexion: (id: number) =>
    pedir<SolicitudSincronizacion>(`/api/v1/conexiones/${id}/sincronizar`, { method: "POST" }),

  // Reglas de facturas (solo administradores)
  reglas: () => pedir<Reglas>("/api/v1/reglas"),
  crearReglaProveedor: (d: DatosReglaProveedor) => pedir<{ id: number }>("/api/v1/reglas/proveedores", enviar("POST", d)),
  editarReglaProveedor: (id: number, d: DatosReglaProveedor) =>
    pedir<{ id: number }>(`/api/v1/reglas/proveedores/${id}`, enviar("PUT", d)),
  eliminarReglaProveedor: (id: number) => pedir<void>(`/api/v1/reglas/proveedores/${id}`, { method: "DELETE" }),
  crearReglaInstalacion: (d: DatosReglaInstalacion) => pedir<{ id: number }>("/api/v1/reglas/instalaciones", enviar("POST", d)),
  editarReglaInstalacion: (id: number, d: DatosReglaInstalacion) =>
    pedir<{ id: number }>(`/api/v1/reglas/instalaciones/${id}`, enviar("PUT", d)),
  eliminarReglaInstalacion: (id: number) => pedir<void>(`/api/v1/reglas/instalaciones/${id}`, { method: "DELETE" }),
  probarFactura: (archivo: string, contenidoBase64: string) =>
    pedir<ResultadoPrueba>("/api/v1/reglas/probar", enviar("POST", { archivo, contenidoBase64 })),
  categorias: () => pedir<Categoria[]>("/api/v1/categorias"),
  unidadesAplicables: (categoria: number, instalacion: number, fecha: string) =>
    pedir<UnidadesAplicables>(`/api/v1/unidades-aplicables?categoria=${categoria}&instalacion=${instalacion}&fecha=${fecha}`),
  registros: (periodo: number) => pedir<Registro[]>(`/api/v1/registros?periodo=${periodo}`),
  resumen: (periodo: number) => pedir<Resumen>(`/api/v1/dashboard/resumen?periodo=${periodo}`),
  porInstalacion: (periodo: number) => pedir<PanelInstalaciones>(`/api/v1/dashboard/por-instalacion?periodo=${periodo}`),
  porCategoria: (periodo: number) => pedir<PanelCategorias>(`/api/v1/dashboard/por-categoria?periodo=${periodo}`),
  vsAnioBase: (periodo: number) => pedir<ComparacionAnioBase>(`/api/v1/dashboard/vs-anio-base?periodo=${periodo}`),
  // Año base y metas de reducción: todos los roles las ven; solo el administrador las cambia.
  metas: () => pedir<Metas>("/api/v1/organizacion/metas"),
  cambiarAnioBase: (anioBase: number | null) =>
    pedir<{ anioBase: number | null }>("/api/v1/organizacion/anio-base", enviar("PUT", { anioBase })),
  crearMeta: (alcance: string | null, anioObjetivo: number, porcentaje: number) =>
    pedir<MetaReduccion>("/api/v1/organizacion/metas", enviar("POST", { alcance, anioObjetivo, porcentaje })),
  eliminarMeta: (id: number) => pedir<void>(`/api/v1/organizacion/metas/${id}`, { method: "DELETE" }),
  serieMensual: (periodo: number) => pedir<SerieMensual>(`/api/v1/dashboard/serie-mensual?periodo=${periodo}`),
  calcular: (periodo: number) =>
    pedir<ResultadoCalculo>(`/api/v1/periodos/${periodo}/calcular`, { method: "POST" }),
  // Cierre y reapertura del período (administradores)
  diagnosticoCierre: (periodo: number) => pedir<DiagnosticoCierre>(`/api/v1/periodos/${periodo}/cierre`),
  cerrarPeriodo: (periodo: number, aceptarAdvertencias: boolean) =>
    pedir<{ bloqueado: boolean }>(`/api/v1/periodos/${periodo}/cerrar`, enviar("POST", { aceptarAdvertencias })),
  reabrirPeriodo: (periodo: number, motivo: string) =>
    pedir<{ bloqueado: boolean }>(`/api/v1/periodos/${periodo}/reabrir`, enviar("POST", { motivo })),
  // Evidencias: todos las ven y descargan; admin y analista adjuntan (base64) y eliminan.
  evidencias: (registro: number) => pedir<Evidencia[]>(`/api/v1/registros/${registro}/evidencias`),
  adjuntarEvidencia: (registro: number, nombre: string, contenidoBase64: string) =>
    pedir<Evidencia>(`/api/v1/registros/${registro}/evidencias`, enviar("POST", { nombre, contenidoBase64 })),
  descargarEvidencia: (id: number, nombre: string) => pedirArchivo(`/api/v1/evidencias/${id}/descargar`, nombre),
  eliminarEvidencia: (id: number) => pedir<void>(`/api/v1/evidencias/${id}`, { method: "DELETE" }),
  trazabilidad: (id: number) => pedir<Trazabilidad>(`/api/v1/registros/${id}/trazabilidad`),
  editarRegistro: (id: number, datos: EdicionRegistro) => pedir<void>(`/api/v1/registros/${id}`, enviar("PUT", datos)),
  transicionRegistro: (id: number, estado: EstadoRegistro, motivo?: string) =>
    pedir<{ id: number; estado: EstadoRegistro }>(`/api/v1/registros/${id}/transicion`, enviar("POST", { estado, motivo })),
  // Selección múltiple del revisor: cada registro se procesa por separado; los que no cambian vienen en `rechazados`.
  transicionRegistros: (ids: number[], estado: EstadoRegistro, motivo?: string) =>
    pedir<{ estado: EstadoRegistro; cambiados: number[]; rechazados: { id: number; codigo: string; mensaje: string }[] }>(
      "/api/v1/registros/transicion", enviar("POST", { ids, estado, motivo })),
  eliminarRegistro: (id: number) =>
    pedir<{ kgDescontados: number | null }>(`/api/v1/registros/${id}`, { method: "DELETE" }),
  // Importación CSV o Excel: confirmar=false solo valida; confirmar=true importa (todo o nada).
  validarImportacion: (periodo: number, archivo: ArchivoImportacion) =>
    pedir<InformeImportacion>(`/api/v1/periodos/${periodo}/importar`, enviar("POST", cuerpoImportacion(archivo, false))),
  importar: (periodo: number, archivo: ArchivoImportacion) =>
    pedir<{ loteId: number; creados: number }>(`/api/v1/periodos/${periodo}/importar`,
      enviar("POST", cuerpoImportacion(archivo, true))),
  plantillaImportacion: (periodo: number) =>
    pedirArchivo(`/api/v1/periodos/${periodo}/importar/plantilla`, "plantilla-registros.xlsx"),
  crearRegistro: (nuevo: NuevoRegistro) => pedir<{ id: number }>("/api/v1/registros", enviar("POST", nuevo)),
  exportar: (periodo: number, formato: FormatoExportacion) =>
    pedirArchivo(`/api/v1/periodos/${periodo}/exportar?formato=${formato}`, `inventario-emisiones.${formato}`),

  // Historial de auditoría (administradores y auditores)
  auditoria: (filtro: FiltroAuditoria, pagina: number, tamano: number) => {
    const q = new URLSearchParams({ pagina: String(pagina), tamano: String(tamano) });
    if (filtro.entidad) q.set("entidad", filtro.entidad);
    if (filtro.id?.trim()) q.set("id", filtro.id.trim());
    if (filtro.desde) q.set("desde", filtro.desde);
    if (filtro.hasta) q.set("hasta", filtro.hasta);
    return pedir<PaginaAuditoria>(`/api/v1/auditoria?${q}`);
  },
};
