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
  estado: EstadoRegistro;
  evidencias: number; // archivos de respaldo adjuntos
};

// Archivo de respaldo de un registro (factura, boleta, foto del medidor, XML del DTE).
export type Evidencia = {
  id: number;
  nombre: string;
  tipoContenido: string | null;
  tamano: number | null;
  hashSha256: string;
  subidoEn: string;
  subidoPor: string | null;
};

// «¿De dónde sale?»: factor y fuente del cálculo vigente de un registro (null si no está calculado).
export type Trazabilidad = {
  registro: { id: number; cantidad: number; unidad: string };
  calculo: {
    cantidadNormalizada: number;
    kgCo2e: number;
    calculadoEn: string;
    metodoAlcance2: "ubicacion" | "mercado" | null;
  } | null;
  factor: {
    id: number;
    descripcion: string;
    region: string | null;
    unidad: string;
    kgCo2e: number;
    vigenteDesde: string;
    vigenteHasta: string | null;
    propio: boolean;
  } | null;
  fuente: {
    nombre: string;
    anio: number;
    version: string;
    url: string | null;
    sinVerificar: boolean;
  } | null;
};

// Flujo de revisión: borrador → revisado → aprobado (solo el revisor lo cambia).
export type EstadoRegistro = "borrador" | "revisado" | "aprobado" | "bloqueado";

export type Resumen = {
  periodoId: number;
  totalTCo2e: number;
  porAlcance: { alcance: CodigoAlcance; tCo2e: number }[];
};

// Paneles de análisis (/dashboard/*). Toneladas redondeadas a 3 decimales; el total se redondea una vez.
export type TotalesAlcance = { alcance: CodigoAlcance; tCo2e: number }[];

export type PanelInstalaciones = {
  periodoId: number;
  totalTCo2e: number;
  instalaciones: { instalacionId: number; nombre: string; registros: number; tCo2e: number; porAlcance: TotalesAlcance }[];
};

export type PanelCategorias = {
  periodoId: number;
  totalTCo2e: number;
  categorias: { categoriaId: number; codigo: string; nombre: string; alcance: CodigoAlcance; registros: number; tCo2e: number }[];
};

export type SerieMensual = {
  periodoId: number;
  anio: number;
  totalTCo2e: number;
  meses: { mes: string; tCo2e: number; porAlcance: TotalesAlcance }[];
};

// Año base y metas de reducción (T9). alcance null = meta sobre el total de emisiones.
export type MetaReduccion = { id: number; alcance: CodigoAlcance | null; anioObjetivo: number; porcentaje: number };
export type Metas = { anioBase: number | null; metas: MetaReduccion[] };

export type TotalesPeriodo = { totalTCo2e: number; porAlcance: TotalesAlcance };

export type AvanceMeta = MetaReduccion & {
  baseTCo2e: number;
  objetivoTCo2e: number;
  // Máximo esperado este año según la trayectoria lineal; null si no se puede evaluar.
  esperadoTCo2e: number | null;
  actualTCo2e: number;
  // Fracción reducida respecto al año base (negativa si subieron).
  reduccion: number | null;
  enCamino: boolean | null;
};

export type ComparacionAnioBase = {
  periodoId: number;
  anio: number;
  anioBase: number | null;
  base: TotalesPeriodo | null;
  actual: TotalesPeriodo;
  variacion: { total: number | null; porAlcance: { alcance: CodigoAlcance; fraccion: number | null }[] } | null;
  metas: AvanceMeta[];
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
  "registro_actividad" | "instalacion" | "usuario" | "periodo" | "factor" | "organizacion" | "conexion"
  | "regla_proveedor" | "regla_instalacion" | "meta_reduccion" | "evidencia";

// Reglas de facturas (SPEC-reglas-asignacion.md).
export type ReglaProveedor = {
  id: number;
  rutEmisor: string;
  nombre: string | null;
  itemContiene: string;
  categoriaId: number;
  categoria: string;
  unidad: string | null;
  instalacionId: number | null;
  instalacion: string | null;
};
export type DatosReglaProveedor = {
  rutEmisor: string;
  nombre: string | null;
  itemContiene: string;
  categoriaId: number | null;
  unidad: string | null;
  instalacionId: number | null;
};
export type CampoReglaInstalacion = "codigo_cliente" | "direccion" | "item";
export type ReglaInstalacion = {
  id: number;
  campo: CampoReglaInstalacion;
  valor: string;
  rutEmisor: string | null;
  instalacionId: number;
  instalacion: string;
  proveedor: string | null;
};
export type DatosReglaInstalacion = {
  campo: CampoReglaInstalacion;
  valor: string;
  rutEmisor: string | null;
  instalacionId: number | null;
};
export type Reglas = { proveedores: ReglaProveedor[]; instalaciones: ReglaInstalacion[] };
export type RegistroPropuesto = {
  categoriaId: number;
  categoria: string | null;
  instalacionId: number;
  instalacion: string;
  cantidad: number;
  unidad: string;
  fechaInicio: string;
  fechaFin: string;
  lineas: number[];
  documento: string;
  origenInstalacion: "codigo_cliente" | "item" | "direccion" | "defecto" | "unica";
};
export type DocumentoProbado = {
  indice: number;
  clave: string;
  tipo: number;
  nombreTipo: string;
  folio: number;
  fechaEmision: string;
  periodoDesde: string | null;
  periodoHasta: string | null;
  emisor: { rut: string; razonSocial: string | null };
  receptor: { rut: string; razonSocial: string | null; codigoInterno: string | null; direccion: string | null };
  items: { linea: number; nombre: string; descripcion: string | null; cantidad: number | null; unidadOriginal: string | null; unidad: string | null }[];
  registros: RegistroPropuesto[];
  pendientes: { codigo: string; mensaje: string; linea: number | null; item: string | null }[];
  ignorados: { linea: number; nombre: string }[];
};
export type ResultadoPrueba = {
  documentos: DocumentoProbado[];
  errores: { codigo: string; mensaje: string; indice: number | null; campo: string | null }[];
};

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
