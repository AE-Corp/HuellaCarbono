import type { Textos } from "./es";

// Textos de la app en inglés. Mismas claves que es.ts.
export const en: Textos = {
  comun: {
    cancelar: "Cancel",
    cerrar: "Close",
    elegir: "Choose…",
    sinElegir: "not chosen",
    formatoFecha: "dd/mm/yyyy",
    meses: ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"],
    diasSemana: ["M", "T", "W", "T", "F", "S", "S"],
    mesAnterior: "Previous month",
    mesSiguiente: "Next month",
    tituloMes: (mes, anio) => `${mes} ${anio}`,
  },

  roles: { admin: "Administrator", analista: "Analyst", revisor: "Reviewer", auditor: "Auditor" },
  alcances: { "1": "Scope 1", "2": "Scope 2", "3": "Scope 3" },
  estados: { borrador: "Draft", revisado: "Reviewed", aprobado: "Approved", bloqueado: "Locked" },

  api: {
    sinConexion: (url) => `Could not connect to ${url}. Check your internet connection or the API address.`,
    porEstado: {
      401: "Your session has ended. Please sign in again.",
      403: "You don't have permission to do this.",
      404: "We couldn't find what you were looking for.",
      429: "Too many attempts. Wait a minute and try again.",
    },
    errorEstado: (estado) => `The API responded with error ${estado}.`,
  },

  sesion: {
    claveTemporal: "Your password is temporary. Sign in to the web version first to change it, then come back to the app.",
  },

  marca: "Emissions inventory",
  logo: (organizacion) => `${organizacion} logo`,

  pantallas: { inventario: "Inventory", registro: "Record", importar: "Import records" },

  ingresar: {
    titulo: "Sign in",
    intro: "Log your facilities' activity from the field. Use the same account as on the web.",
    correo: "Email",
    clave: "Password",
    faltanDatos: "Enter your email and password.",
    error: "Could not sign in.",
    boton: "Sign in",
  },

  menu: {
    abrir: "Menu",
    cerrar: "Close menu",
    apariencia: "Appearance",
    temas: { sistema: "System", claro: "Light", oscuro: "Dark" },
    tema: (nombre) => `${nombre} theme`,
    idioma: "Language",
    idiomaSistema: "System",
    importar: "Import Excel or CSV",
    descargarPdf: "Download PDF report",
    descargarExcel: "Download Excel report",
    salir: "Sign out",
  },

  informe: {
    preparando: (formato) => `Preparing the ${formato} report…`,
    error: "Could not download the report.",
    sinCompartir: "This device doesn't support sharing files.",
  },

  inventario: {
    tituloAnio: (anio) => `Inventory ${anio}`,
    sesionDe: (titulo, nombre, rol) => `${titulo}. Signed in as ${nombre}, ${rol}`,
    errorCargar: "Could not load the inventory.",
    total: (anio) => `Total ${anio}`,
    cerrado: "Closed",
    abierto: "Open",
    totalAccesible: (toneladas) => `${toneladas} tonnes of CO2 equivalent`,
    calculados: (n) => (n === 1 ? "1 record calculated." : `${n} records calculated.`),
    sinFactorAplicable: (n) => `${n} with no applicable factor (review them on the web).`,
    conError: (n) => `${n} with errors.`,
    errorCalcular: "Could not calculate.",
    salirTitulo: "Sign out",
    salirPregunta: "Do you want to sign out of your account on this phone?",
    salir: "Sign out",
    pendientes: (n) =>
      `${n === 1 ? "1 record not calculated." : `${n} records not calculated.`} They aren't added to the total until calculated.`,
    calcular: "Calculate period",
    registros: (n) => `Records · ${n}`,
    sinPeriodos: "Your organization has no periods yet. An administrator can create them in the web version.",
    vacioConPermiso: "This period has no records. Add the first one with “New record”.",
    vacio: "This period has no records.",
    nuevo: "＋  New record",
    sinDocumento: "No document",
    sinFactor: "No factor",
    sinCalcular: "Not calculated",
  },

  registro: {
    titulos: { nuevo: "New record", editar: "Edit record", ver: "Record" },
    motivos: {
      categoria: "This category has no emission factors: the record can't be calculated.",
      region: "There is no factor for this category in the facility's region.",
      fecha: "No factor for this category is valid on the start date.",
    },
    soloLectura: "Your role lets you view records, not change them.",
    periodoCerrado: "The period is closed and can't be changed.",
    noEditable: "Only draft or reviewed records can be edited.",
    instalacion: "Facility",
    categoria: "Category",
    desde: "From",
    hasta: "To",
    cantidad: "Quantity",
    unidad: "Unit",
    documento: "Invoice no. (optional)",
    elegirParaUnidades: "Choose a facility, category and start date to see the units.",
    errores: {
      elegirInstalacion: "Choose the facility and the category.",
      fechas: (anio) => `Enter dates as dd/mm/yyyy, for example 01/03/${anio}.`,
      finAntesDeInicio: "The end date can't be earlier than the start date.",
      cantidad: "The quantity must be a number greater than zero.",
      unidad: "Choose the unit.",
      guardar: "Could not save the record.",
      eliminar: "Could not delete.",
    },
    guardar: "Save changes",
    agregar: "Add record",
    eliminarBoton: "Delete record",
    eliminarTitulo: "Delete record",
    eliminarMensaje: (documento, kg) =>
      `${documento ?? "This record"} will be deleted.` +
      (kg !== null ? ` The period total will drop by ${kg} kg CO₂e.` : "") +
      " This can't be undone.",
    eliminar: "Delete",
  },

  importar: {
    titulo: (anio) => `Import · ${anio}`,
    intro: (anio) =>
      `Records are added to the ${anio} period as drafts. If any row has an error, nothing is imported: ` +
      "fix the file and upload it again.",
    paso1: "1. Prepare the file",
    paso1Texto: "Excel (.xlsx) or CSV, with one row per record and this header. The template with drop-down lists " +
      "can be downloaded from the web version.",
    // Las claves son los nombres de columna del archivo: no se traducen.
    columnas: {
      instalacion: "Facility name",
      categoria: "Code (e.g. S2_ELEC) or name",
      fecha_inicio: "dd/mm/yyyy, within the year",
      fecha_fin: "dd/mm/yyyy, on or after the start",
      cantidad: "Greater than zero, with decimal comma (1500,5)",
      unidad: "l, gal, m3, kwh, mwh, km, kg, t, usd…",
      documento: "Optional: invoice no. (must be unique)",
    },
    paso2: "2. Upload and review",
    elegir: "Choose file",
    elegirOtro: "Choose another file",
    archivo: (nombre) => `File: ${nombre}`,
    revisando: "Checking the file…",
    errores: {
      xlsAntiguo: "Old .xls files can't be read. Save it as .xlsx (Excel Workbook) or as CSV.",
      formato: "Choose an Excel (.xlsx) or CSV file.",
      tamano: "The file is larger than 2 MB. Split it into several files.",
      leer: "Could not read the file.",
      importar: "Could not import the file.",
    },
    filasConError: (filas, total) =>
      `${filas === 1 ? "1 row has" : `${filas} rows have`} errors (out of ${total}). ` +
      "Fix the file and upload it again: nothing is imported until there are no errors.",
    fila: (fila, columna) => `Row ${fila}${columna ? ` · ${columna}` : ""}`,
    primeros: (mostrados, total) => `Showing the first ${mostrados} of ${total} errors.`,
    listos: (n) => `${n === 1 ? "1 record" : `${n} records`} ready to import.`,
    filas: (n) => (n === 1 ? "1 row" : `${n} rows`),
    boton: (n) => (n === null ? "Import" : `Import ${n} ${n === 1 ? "record" : "records"}`),
    listoTitulo: "Import complete",
    listoMensaje: (n) =>
      `${n === 1 ? "1 record was" : `${n} records were`} imported as drafts. ` +
      "Calculate the period to add them to the total.",
  },
};
