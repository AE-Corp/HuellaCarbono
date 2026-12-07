import type { Textos } from "./es";

// Textos de la app en coreano. Mismas claves que es.ts.
export const ko: Textos = {
  comun: {
    cancelar: "취소",
    cerrar: "닫기",
    elegir: "선택…",
    sinElegir: "선택 안 됨",
    formatoFecha: "dd/mm/yyyy",
    meses: ["1월", "2월", "3월", "4월", "5월", "6월", "7월", "8월", "9월", "10월", "11월", "12월"],
    diasSemana: ["월", "화", "수", "목", "금", "토", "일"],
    mesAnterior: "이전 달",
    mesSiguiente: "다음 달",
    tituloMes: (mes, anio) => `${anio}년 ${mes}`,
  },

  roles: { admin: "관리자", analista: "분석가", revisor: "검토자", auditor: "감사자" },
  alcances: { "1": "Scope 1", "2": "Scope 2", "3": "Scope 3" },
  estados: { borrador: "초안", revisado: "검토됨", aprobado: "승인됨", bloqueado: "잠김" },

  api: {
    sinConexion: (url) => `${url}에 연결할 수 없습니다. 인터넷 연결이나 API 주소를 확인하세요.`,
    porEstado: {
      401: "세션이 만료되었습니다. 다시 로그인하세요.",
      403: "이 작업을 수행할 권한이 없습니다.",
      404: "요청한 항목을 찾을 수 없습니다.",
      429: "시도 횟수가 너무 많습니다. 1분 후에 다시 시도하세요.",
    },
    errorEstado: (estado) => `API 오류가 발생했습니다(${estado}).`,
  },

  sesion: {
    claveTemporal: "임시 비밀번호입니다. 먼저 웹 버전에 로그인하여 비밀번호를 변경한 후 앱으로 돌아오세요.",
  },

  marca: "배출량 인벤토리",
  logo: (organizacion) => `${organizacion} 로고`,

  pantallas: { inventario: "인벤토리", registro: "기록", importar: "기록 가져오기" },

  ingresar: {
    titulo: "로그인",
    intro: "현장에서 시설의 활동 데이터를 기록하세요. 웹과 같은 계정을 사용합니다.",
    correo: "이메일",
    clave: "비밀번호",
    faltanDatos: "이메일과 비밀번호를 입력하세요.",
    error: "로그인할 수 없습니다.",
    boton: "로그인",
  },

  menu: {
    abrir: "메뉴",
    cerrar: "메뉴 닫기",
    apariencia: "화면 모드",
    temas: { sistema: "시스템", claro: "라이트", oscuro: "다크" },
    tema: (nombre) => `${nombre} 테마`,
    idioma: "언어",
    idiomaSistema: "시스템",
    importar: "Excel 또는 CSV 가져오기",
    descargarPdf: "PDF 보고서 다운로드",
    descargarExcel: "Excel 보고서 다운로드",
    salir: "로그아웃",
  },

  informe: {
    preparando: (formato) => `${formato} 보고서를 준비하는 중…`,
    error: "보고서를 다운로드하지 못했습니다.",
    sinCompartir: "이 기기에서는 파일을 공유할 수 없습니다.",
  },

  inventario: {
    tituloAnio: (anio) => `${anio}년 인벤토리`,
    sesionDe: (titulo, nombre, rol) => `${titulo}. ${nombre}(${rol})님으로 로그인됨`,
    errorCargar: "인벤토리를 불러올 수 없습니다.",
    total: (anio) => `${anio}년 합계`,
    cerrado: "마감",
    abierto: "진행 중",
    totalAccesible: (toneladas) => `이산화탄소 환산 ${toneladas}톤`,
    calculados: (n) => `기록 ${n}건을 계산했습니다.`,
    sinFactorAplicable: (n) => `${n}건은 적용 가능한 배출계수가 없습니다(웹에서 확인하세요).`,
    conError: (n) => `${n}건에서 오류가 발생했습니다.`,
    errorCalcular: "계산할 수 없습니다.",
    salirTitulo: "로그아웃",
    salirPregunta: "이 휴대폰에서 로그아웃하시겠습니까?",
    salir: "로그아웃",
    pendientes: (n) => `계산되지 않은 기록이 ${n}건 있습니다. 계산하기 전에는 합계에 포함되지 않습니다.`,
    calcular: "기간 계산",
    registros: (n) => `기록 · ${n}`,
    sinPeriodos: "조직에 아직 기간이 없습니다. 관리자가 웹 버전에서 만들 수 있습니다.",
    vacioConPermiso: "이 기간에는 기록이 없습니다. «새 기록»으로 첫 기록을 추가하세요.",
    vacio: "이 기간에는 기록이 없습니다.",
    nuevo: "＋  새 기록",
    sinDocumento: "문서 없음",
    sinFactor: "배출계수 없음",
    sinCalcular: "미계산",
  },

  registro: {
    titulos: { nuevo: "새 기록", editar: "기록 수정", ver: "기록" },
    motivos: {
      categoria: "이 카테고리에는 배출계수가 없어 기록을 계산할 수 없습니다.",
      region: "시설 지역에 해당하는 이 카테고리의 배출계수가 없습니다.",
      fecha: "시작일에 유효한 이 카테고리의 배출계수가 없습니다.",
    },
    soloLectura: "현재 역할은 기록을 조회만 할 수 있고 수정할 수 없습니다.",
    periodoCerrado: "기간이 마감되어 변경할 수 없습니다.",
    noEditable: "초안 또는 검토됨 상태의 기록만 수정할 수 있습니다.",
    instalacion: "시설",
    categoria: "카테고리",
    desde: "시작일",
    hasta: "종료일",
    cantidad: "수량",
    unidad: "단위",
    documento: "송장 번호(선택)",
    elegirParaUnidades: "단위를 보려면 시설, 카테고리, 시작일을 선택하세요.",
    errores: {
      elegirInstalacion: "시설과 카테고리를 선택하세요.",
      fechas: (anio) => `날짜를 dd/mm/yyyy 형식으로 입력하세요(예: 01/03/${anio}).`,
      finAntesDeInicio: "종료일은 시작일보다 앞설 수 없습니다.",
      cantidad: "수량은 0보다 큰 숫자여야 합니다.",
      unidad: "단위를 선택하세요.",
      guardar: "기록을 저장할 수 없습니다.",
      eliminar: "삭제할 수 없습니다.",
    },
    guardar: "변경 사항 저장",
    agregar: "기록 추가",
    eliminarBoton: "기록 삭제",
    eliminarTitulo: "기록 삭제",
    eliminarMensaje: (documento, kg) =>
      `${documento ?? "이 기록"}을(를) 삭제합니다.` +
      (kg !== null ? ` 기간 합계가 ${kg} kg CO₂e 줄어듭니다.` : "") +
      " 이 작업은 되돌릴 수 없습니다.",
    eliminar: "삭제",
  },

  importar: {
    titulo: (anio) => `가져오기 · ${anio}`,
    intro: (anio) =>
      `기록은 ${anio}년 기간에 초안으로 추가됩니다. 한 행이라도 오류가 있으면 아무것도 가져오지 않습니다. ` +
      "파일을 수정한 후 다시 업로드하세요.",
    paso1: "1. 파일 준비",
    paso1Texto: "Excel(.xlsx) 또는 CSV 파일에 기록당 한 행씩, 아래 헤더를 사용하세요. 드롭다운 목록이 포함된 " +
      "템플릿은 웹 버전에서 다운로드할 수 있습니다.",
    columnas: {
      instalacion: "시설 이름",
      categoria: "코드(예: S2_ELEC) 또는 이름",
      fecha_inicio: "dd/mm/yyyy, 해당 연도 내",
      fecha_fin: "dd/mm/yyyy, 시작일과 같거나 이후",
      cantidad: "0보다 큰 값, 소수점은 쉼표(1500,5)",
      unidad: "l, gal, m3, kwh, mwh, km, kg, t, usd…",
      documento: "선택: 송장 번호(중복 불가)",
    },
    paso2: "2. 업로드 및 확인",
    elegir: "파일 선택",
    elegirOtro: "다른 파일 선택",
    archivo: (nombre) => `파일: ${nombre}`,
    revisando: "파일을 확인하는 중…",
    errores: {
      xlsAntiguo: "이전 형식의 .xls 파일은 읽을 수 없습니다. .xlsx(Excel 통합 문서) 또는 CSV로 저장하세요.",
      formato: "Excel(.xlsx) 또는 CSV 파일을 선택하세요.",
      tamano: "파일이 2MB를 초과합니다. 여러 파일로 나누세요.",
      leer: "파일을 읽을 수 없습니다.",
      importar: "파일을 가져올 수 없습니다.",
    },
    filasConError: (filas, total) =>
      `전체 ${total}행 중 ${filas}행에 오류가 있습니다. ` +
      "파일을 수정한 후 다시 업로드하세요. 오류가 모두 해결될 때까지 아무것도 가져오지 않습니다.",
    fila: (fila, columna) => `${fila}행${columna ? ` · ${columna}` : ""}`,
    primeros: (mostrados, total) => `오류 ${total}개 중 처음 ${mostrados}개를 표시합니다.`,
    listos: (n) => `기록 ${n}건을 가져올 준비가 되었습니다.`,
    filas: (n) => `${n}행`,
    boton: (n) => (n === null ? "가져오기" : `기록 ${n}건 가져오기`),
    listoTitulo: "가져오기 완료",
    listoMensaje: (n) => `기록 ${n}건을 초안으로 가져왔습니다. 합계에 반영하려면 기간을 계산하세요.`,
  },
};
