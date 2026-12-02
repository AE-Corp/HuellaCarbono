// Tipos de la API (los mismos que web/src/tipos.ts, solo lo que usa la app móvil).
export type CodigoAlcance = "1" | "2" | "3";
export type Rol = "admin" | "analista" | "revisor" | "auditor";

export type Sesion = {
  id: number;
  nombre: string;
  email: string;
  rol: Rol;
  // logo: ruta de la imagen en la API (/api/v1/organizacion/logo?v=…), o null si la organización no tiene.
  organizacion: { id: number; nombre: string; logo: string | null };
  debeCambiarClave: boolean;
};

export type Periodo = { id: number; anio: number; bloqueado: boolean };

export type Instalacion = { id: number; nombre: string; tipo: string | null; pais: string; region: string | null };

export type Categoria = { id: number; alcance: CodigoAlcance; codigo: string; nombre: string };

export type UnidadesAplicables = {
  unidades: string[];
  motivo: "categoria" | "region" | "fecha" | null;
  region: string | null;
};

export type Registro = {
  id: number;
  alcance: CodigoAlcance;
  categoria: string;
  cantidad: number;
  unidad: string;
  referenciaDoc: string | null;
  fechaInicio: string;
  fechaFin: string;
  kgCo2e: number | null;
  instalacionId: number;
  categoriaId: number;
  estado: string;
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

export type DatosRegistro = {
  instalacionId: number;
  categoriaId: number;
  fechaInicio: string;
  fechaFin: string;
  cantidad: number;
  unidad: string;
  referenciaDoc: string | null;
};

export type ErrorImportacion = { fila: number; columna: string | null; mensaje: string };

export type InformeImportacion = {
  filas: number;
  validas: number;
  totalErrores: number;
  errores: ErrorImportacion[];
  resumen: { categoria: string; unidad: string; filas: number; cantidad: number }[];
};
