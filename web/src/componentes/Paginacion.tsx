// Navegación entre páginas de una tabla: "Mostrando X–Y de Z", filas por página y
// Anterior / números / Siguiente. Las páginas lejanas se resumen con "…".

type Props = {
  pagina: number;
  tamano: number;
  total: number;
  tamanos?: number[];
  cargando?: boolean;
  etiqueta?: string;
  onPagina: (pagina: number) => void;
  onTamano?: (tamano: number) => void;
};

// Páginas a mostrar: la primera, la última y dos a cada lado de la actual; "…" donde se saltan páginas.
// Ej.: actual 7 de 20 → 1 … 5 6 7 8 9 … 20.
export function paginasVisibles(actual: number, totalPaginas: number): (number | "…")[] {
  const alrededor = 2;
  const resultado: (number | "…")[] = [];
  for (let p = 1; p <= totalPaginas; p++) {
    const cerca = Math.abs(p - actual) <= alrededor;
    if (p === 1 || p === totalPaginas || cerca) resultado.push(p);
    else if (resultado[resultado.length - 1] !== "…") resultado.push("…");
  }
  // Un "…" que esconde una sola página no ahorra espacio: se muestra la página.
  return resultado.map((v, i) =>
    v === "…" && typeof resultado[i - 1] === "number" && typeof resultado[i + 1] === "number"
      && (resultado[i + 1] as number) - (resultado[i - 1] as number) === 2
      ? (resultado[i - 1] as number) + 1
      : v);
}

const numero = new Intl.NumberFormat("es-CL");

export function Paginacion({
  pagina, tamano, total, tamanos = [10, 25, 50, 100], cargando = false, etiqueta = "Paginación", onPagina, onTamano,
}: Props) {
  const totalPaginas = Math.max(1, Math.ceil(total / tamano));
  const desde = total === 0 ? 0 : (pagina - 1) * tamano + 1;
  const hasta = Math.min(pagina * tamano, total);

  // Si todo cabe en una página con el tamaño más chico, la barra no aporta nada.
  if (total <= Math.min(...tamanos) && pagina === 1) return null;

  return (
    <nav className="paginacion" aria-label={etiqueta}>
      <p className="paginacion__resumen" aria-live="polite">
        {total === 0 ? "Sin resultados"
          : <>Mostrando <strong>{numero.format(desde)}–{numero.format(hasta)}</strong> de {numero.format(total)}</>}
      </p>

      {onTamano && (
        <label className="paginacion__tamano">
          <span>Filas por página</span>
          <select value={tamano} disabled={cargando} onChange={(e) => onTamano(Number(e.target.value))}>
            {tamanos.map((t) => <option key={t} value={t}>{t}</option>)}
          </select>
        </label>
      )}

      {totalPaginas > 1 && (
        <ul className="paginacion__paginas">
          <li>
            <button type="button" className="paginacion__boton paginacion__boton--paso"
              disabled={cargando || pagina <= 1} onClick={() => onPagina(pagina - 1)}>
              <span aria-hidden="true">‹</span> Anterior
            </button>
          </li>
          {paginasVisibles(pagina, totalPaginas).map((p, i) =>
            p === "…" ? (
              <li key={`salto-${i}`} className="paginacion__salto" aria-hidden="true">…</li>
            ) : (
              <li key={p} className="paginacion__numero">
                <button type="button" className="paginacion__boton" disabled={cargando && p !== pagina}
                  aria-current={p === pagina ? "page" : undefined}
                  aria-label={`Página ${p}${p === pagina ? ", actual" : ""}`}
                  onClick={() => p !== pagina && onPagina(p)}>
                  {p}
                </button>
              </li>
            ))}
          <li className="paginacion__indicador" aria-hidden="true">{pagina} / {totalPaginas}</li>
          <li>
            <button type="button" className="paginacion__boton paginacion__boton--paso"
              disabled={cargando || pagina >= totalPaginas} onClick={() => onPagina(pagina + 1)}>
              Siguiente <span aria-hidden="true">›</span>
            </button>
          </li>
        </ul>
      )}
    </nav>
  );
}
