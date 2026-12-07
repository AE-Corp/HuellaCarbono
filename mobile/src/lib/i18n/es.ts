import type { CodigoAlcance, Rol } from "../tipos";

// Textos de la app en español. Es el diccionario de referencia: su forma define el tipo `Textos`, y cada
// idioma nuevo (ko.ts, …) debe tener exactamente las mismas claves (TypeScript avisa si falta alguna).
// Los textos con datos son funciones, así cada idioma ordena las palabras y maneja los plurales a su modo.
export const es = {
  comun: {
    cancelar: "Cancelar",
    cerrar: "Cerrar",
    elegir: "Elegir…",
    sinElegir: "sin elegir",
    formatoFecha: "dd/mm/aaaa",
    meses: ["Enero", "Febrero", "Marzo", "Abril", "Mayo", "Junio", "Julio", "Agosto", "Septiembre", "Octubre", "Noviembre", "Diciembre"],
    diasSemana: ["L", "M", "M", "J", "V", "S", "D"],
    mesAnterior: "Mes anterior",
    mesSiguiente: "Mes siguiente",
    tituloMes: (mes: string, anio: number) => `${mes} ${anio}`,
  },

  roles: { admin: "Administrador", analista: "Analista", revisor: "Revisor", auditor: "Auditor" } as Record<Rol, string>,
  alcances: { "1": "Alcance 1", "2": "Alcance 2", "3": "Alcance 3" } as Record<CodigoAlcance, string>,
  estados: { borrador: "Borrador", revisado: "Revisado", aprobado: "Aprobado", bloqueado: "Bloqueado" } as Record<string, string>,

  api: {
    sinConexion: (url: string) => `No se pudo conectar con ${url}. Revisa la conexión a internet o la dirección de la API.`,
    porEstado: {
      401: "Tu sesión terminó. Vuelve a ingresar.",
      403: "No tienes permiso para realizar esta acción.",
      404: "No se encontró lo que buscabas.",
      429: "Demasiados intentos. Espera un minuto e inténtalo de nuevo.",
    } as Record<number, string>,
    errorEstado: (estado: number) => `La API respondió con error ${estado}.`,
  },

  sesion: {
    claveTemporal: "Tu contraseña es temporal. Ingresa primero en la versión web para cambiarla y luego vuelve a la app.",
  },

  marca: "Inventario de emisiones",
  logo: (organizacion: string) => `Logo de ${organizacion}`,

  pantallas: { inventario: "Inventario", registro: "Registro", importar: "Importar registros" },

  ingresar: {
    titulo: "Ingresar",
    intro: "Registra la actividad de tus instalaciones desde terreno. Usa la misma cuenta que en la web.",
    correo: "Correo",
    clave: "Contraseña",
    faltanDatos: "Escribe tu correo y tu contraseña.",
    error: "No se pudo ingresar.",
    boton: "Ingresar",
  },

  menu: {
    abrir: "Menú",
    cerrar: "Cerrar menú",
    apariencia: "Apariencia",
    temas: { sistema: "Sistema", claro: "Claro", oscuro: "Oscuro" },
    tema: (nombre: string) => `Tema ${nombre}`,
    idioma: "Idioma",
    idiomaSistema: "Sistema",
    importar: "Importar Excel o CSV",
    descargarPdf: "Descargar informe PDF",
    descargarExcel: "Descargar informe Excel",
    salir: "Cerrar sesión",
  },

  informe: {
    preparando: (formato: string) => `Preparando el informe ${formato}…`,
    error: "No se pudo descargar el informe.",
    sinCompartir: "Este dispositivo no permite compartir archivos.",
  },

  inventario: {
    tituloAnio: (anio: number) => `Inventario ${anio}`,
    sesionDe: (titulo: string, nombre: string, rol: string) => `${titulo}. Sesión de ${nombre}, ${rol}`,
    errorCargar: "No se pudo cargar el inventario.",
    total: (anio: number) => `Total ${anio}`,
    cerrado: "Cerrado",
    abierto: "Abierto",
    totalAccesible: (toneladas: string) => `${toneladas} toneladas de CO2 equivalente`,
    calculados: (n: number) => (n === 1 ? "1 registro calculado." : `${n} registros calculados.`),
    sinFactorAplicable: (n: number) => `${n} sin factor aplicable (revísalos en la web).`,
    conError: (n: number) => `${n} con error.`,
    errorCalcular: "No se pudo calcular.",
    salirTitulo: "Cerrar sesión",
    salirPregunta: "¿Quieres salir de tu cuenta en este teléfono?",
    salir: "Salir",
    pendientes: (n: number) =>
      `${n === 1 ? "1 registro sin calcular." : `${n} registros sin calcular.`} No se suman al total hasta calcular.`,
    calcular: "Calcular período",
    registros: (n: number) => `Registros · ${n}`,
    sinPeriodos: "Tu organización todavía no tiene períodos. Un administrador puede crearlos en la versión web.",
    vacioConPermiso: "Este período no tiene registros. Agrega el primero con «Nuevo registro».",
    vacio: "Este período no tiene registros.",
    nuevo: "＋  Nuevo registro",
    sinDocumento: "Sin documento",
    sinFactor: "Sin factor",
    sinCalcular: "Sin calcular",
  },

  registro: {
    titulos: { nuevo: "Nuevo registro", editar: "Editar registro", ver: "Registro" },
    motivos: {
      categoria: "Esta categoría no tiene factores de emisión: el registro no se podrá calcular.",
      region: "No hay factor de esta categoría para la región de la instalación.",
      fecha: "Ningún factor de esta categoría está vigente en la fecha de inicio.",
    } as Record<string, string>,
    soloLectura: "Tu rol permite consultar, no modificar registros.",
    periodoCerrado: "El período está cerrado y no admite cambios.",
    noEditable: "Solo se pueden editar registros en borrador o revisados.",
    instalacion: "Instalación",
    categoria: "Categoría",
    desde: "Desde",
    hasta: "Hasta",
    cantidad: "Cantidad",
    unidad: "Unidad",
    documento: "N.º de factura (opcional)",
    elegirParaUnidades: "Elige instalación, categoría y fecha de inicio para ver las unidades.",
    errores: {
      elegirInstalacion: "Elige la instalación y la categoría.",
      fechas: (anio: number) => `Escribe las fechas como dd/mm/aaaa, por ejemplo 01/03/${anio}.`,
      finAntesDeInicio: "La fecha de término no puede ser anterior a la de inicio.",
      cantidad: "La cantidad debe ser un número mayor que cero.",
      unidad: "Elige la unidad.",
      guardar: "No se pudo guardar el registro.",
      eliminar: "No se pudo eliminar.",
    },
    guardar: "Guardar cambios",
    agregar: "Agregar registro",
    eliminarBoton: "Eliminar registro",
    eliminarTitulo: "Eliminar registro",
    eliminarMensaje: (documento: string | null, kg: string | null) =>
      `Se eliminará ${documento ?? "este registro"}.` +
      (kg !== null ? ` El total del período bajará ${kg} kg CO₂e.` : "") +
      " No se puede deshacer.",
    eliminar: "Eliminar",
  },

  importar: {
    titulo: (anio: string) => `Importar · ${anio}`,
    intro: (anio: string) =>
      `Los registros se agregan al período ${anio} en borrador. Si alguna fila tiene un error no se importa ` +
      "ninguna: corrige el archivo y vuelve a cargarlo.",
    paso1: "1. Prepara el archivo",
    paso1Texto: "Excel (.xlsx) o CSV, con una fila por registro y esta cabecera. La plantilla con listas desplegables " +
      "se descarga desde la versión web.",
    // Las claves son los nombres de columna del archivo: no se traducen.
    columnas: {
      instalacion: "Nombre de la instalación",
      categoria: "Código (p. ej. S2_ELEC) o nombre",
      fecha_inicio: "dd/mm/aaaa, dentro del año",
      fecha_fin: "dd/mm/aaaa, igual o posterior al inicio",
      cantidad: "Mayor que cero, con coma decimal (1500,5)",
      unidad: "l, gal, m3, kwh, mwh, km, kg, t, usd…",
      documento: "Opcional: n.º de factura (no se repite)",
    },
    paso2: "2. Carga y revisa",
    elegir: "Elegir archivo",
    elegirOtro: "Elegir otro archivo",
    archivo: (nombre: string) => `Archivo: ${nombre}`,
    revisando: "Revisando el archivo…",
    errores: {
      xlsAntiguo: "Los .xls antiguos no se pueden leer. Guárdalo como .xlsx (Libro de Excel) o como CSV.",
      formato: "Elige un archivo Excel (.xlsx) o CSV.",
      tamano: "El archivo supera los 2 MB. Divídelo en varios archivos.",
      leer: "No se pudo leer el archivo.",
      importar: "No se pudo importar el archivo.",
    },
    filasConError: (filas: number, total: number) =>
      `${filas === 1 ? "1 fila tiene" : `${filas} filas tienen`} errores (de ${total}). ` +
      "Corrige el archivo y vuelve a cargarlo: no se importa nada hasta que no haya errores.",
    fila: (fila: number, columna: string | null) => `Fila ${fila}${columna ? ` · ${columna}` : ""}`,
    primeros: (mostrados: number, total: number) => `Se muestran los primeros ${mostrados} de ${total} errores.`,
    listos: (n: number) => `${n === 1 ? "1 registro listo" : `${n} registros listos`} para importar.`,
    filas: (n: number) => (n === 1 ? "1 fila" : `${n} filas`),
    boton: (n: number | null) => (n === null ? "Importar" : `Importar ${n} ${n === 1 ? "registro" : "registros"}`),
    listoTitulo: "Importación lista",
    listoMensaje: (n: number) =>
      `${n === 1 ? "Se importó 1 registro" : `Se importaron ${n} registros`} en borrador. ` +
      "Calcula el período para sumarlos al total.",
  },
};

export type Textos = typeof es;
