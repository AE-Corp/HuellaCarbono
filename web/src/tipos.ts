export type CodigoAlcance = "1" | "2" | "3";

export type Periodo = { id: number; anio: number; bloqueado: boolean };

export type Instalacion = {
  id: number;
  nombre: string;
  tipo: string | null;
  pais: string;
  region: string | null;
};

export type Categoria = {
  id: number;
  alcance: CodigoAlcance;
  codigo: string;
  nombre: string;
};

// Respuesta de /unidades-aplicables. `error` lo agrega el formulario si la consulta falla.
export type UnidadesAplicables = {
  unidades: string[]; // en minúsculas
  motivo: "categoria" | "region" | "fecha" | null; // qué falta cuando no hay unidades
  region: string | null;
  error?: boolean;
};

export type Registro = {
  id: number;
  alcance: CodigoAlcance;
  categoria: string;
  cantidad: number;
  unidad: string;
  referenciaDoc: string | null;
  fechaInicio: string; // AAAA-MM-DD
  kgCo2e: number | null; // null = sin cálculo vigente
  instalacionId: number;
  categoriaId: number;
  fechaFin: string;
  estado: string; // borrador, revisado, aprobado o bloqueado
};

export type Resumen = {
  periodoId: number;
  totalTCo2e: number;
  porAlcance: { alcance: CodigoAlcance; tCo2e: number }[];
};

export type ResultadoCalculo = {
  calculados: number;
  sinFactor: number[];
  errores: { registroId: number; mensaje: string }[];
};

export type EdicionRegistro = Omit<NuevoRegistro, "periodoId">;

export type NuevoRegistro = {
  instalacionId: number;
  periodoId: number;
  categoriaId: number;
  fechaInicio: string;
  fechaFin: string;
  cantidad: number;
  unidad: string;
  referenciaDoc: string | null;
};

export type Rol = "admin" | "analista" | "revisor" | "auditor";

export type Sesion = {
  id: number;
  nombre: string;
  email: string;
  rol: Rol;
  // logo: URL de la imagen en la API, o null si la organización no tiene.
  organizacion: { id: number; nombre: string; logo: string | null };
  debeCambiarClave: boolean;
};

export type NuevaCuenta = {
  organizacion: string;
  pais: string;
  nombre: string;
  email: string;
  clave: string;
};

export type UsuarioOrg = {
  id: number;
  nombre: string;
  email: string;
  rol: Rol;
  activo: boolean;
  debeCambiarClave: boolean;
  ultimoAcceso: string | null;
};

export type NuevoUsuario = { nombre: string; email: string; rol: Rol; claveTemporal: string };
export type EdicionUsuario = { nombre: string; rol: Rol; activo: boolean };

export type DatosInstalacion = {
  nombre: string;
  tipo: string | null;
  pais: string;
  region: string | null;
};

export type EntidadAuditada =
  "registro_actividad" | "instalacion" | "usuario" | "periodo" | "factor" | "organizacion" | "conexion";

// Conexión con una herramienta externa. La llave solo llega al crearla o rotarla (LlaveNueva).
export type ConexionHerramienta = {
  id: number;
  nombre: string;
  prefijo: string;
  activa: boolean;
  creadoEn: string;
  ultimoUso: string | null;
  revocadaEn: string | null;
};
export type LlaveNueva = { id: number; nombre?: string; prefijo: string; llave: string; urlBase: string };

// Factor de emisión: del catálogo común (propio = false) o de la organización (propio = true).
export type FactorEmision = {
  id: number;
  categoriaId: number;
  categoria: string;
  alcance: CodigoAlcance;
  descripcion: string;
  region: string | null;
  unidad: string;
  kgCo2e: number;
  vigenteDesde: string;
  vigenteHasta: string | null;
  fuente: string;
  fuenteAnio: number;
  fuenteUrl: string | null;
  propio: boolean;
};

// Estado de un período antes de cerrarlo: lo que quedaría fuera del total.
export type DiagnosticoCierre = {
  bloqueado: boolean;
  registros: number;
  sinCalcular: number;
  sinFactor: number;
  totalTCo2e: number;
  advertencias: string[];
};

export type NuevoFactor = {
  categoriaId: number;
  descripcion: string;
  region: string | null;
  unidad: string;
  kgCo2e: number;
  vigenteDesde: string;
  vigenteHasta: string | null;
  fuente: string;
  fuenteAnio: number;
  fuenteUrl: string | null;
};

export type EntradaAuditoria = {
  id: number;
  fecha: string; // ISO
  entidad: EntidadAuditada;
  entidadId: number;
  accion: string;
  antes: Record<string, unknown> | null;
  despues: Record<string, unknown> | null;
  usuario: { id: number; nombre: string; email: string };
};

export type PaginaAuditoria = {
  elementos: EntradaAuditoria[];
  pagina: number;
  tamano: number;
  total: number;
  hayMas: boolean;
};

export type FiltroAuditoria = {
  entidad?: EntidadAuditada | "";
  id?: string;
  desde?: string;
  hasta?: string;
};

export type ErrorImportacion = { fila: number; columna: string | null; mensaje: string };

export type InformeImportacion = {
  filas: number;
  validas: number;
  totalErrores: number;
  errores: ErrorImportacion[];
  resumen: { categoria: string; unidad: string; filas: number; cantidad: number }[];
};
