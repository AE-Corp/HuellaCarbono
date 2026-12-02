import { useMemo, useRef, useState } from "react";

// Paginación en el navegador para listas que ya están cargadas completas (registros del período,
// factores, instalaciones, usuarios). Devuelve la porción visible y las props para <Paginacion>.
export function usePaginacion<T>(items: T[], tamanoInicial = 25, reinicio?: unknown) {
  const [pagina, setPagina] = useState(1);
  const [tamano, setTamano] = useState(tamanoInicial);
  const arriba = useRef<HTMLDivElement>(null);

  const [reinicioPrevio, setReinicioPrevio] = useState(reinicio);
  if (!Object.is(reinicio, reinicioPrevio)) {
    setReinicioPrevio(reinicio);
    setPagina(1);
  }

  const totalPaginas = Math.max(1, Math.ceil(items.length / tamano));
  const actual = Math.min(pagina, totalPaginas);
  const visibles = useMemo(
    () => items.slice((actual - 1) * tamano, actual * tamano),
    [items, actual, tamano],
  );

  return {
    visibles,
    // Para el contenedor de la tabla: al cambiar de página la vista vuelve a su inicio.
    arriba,
    props: {
      pagina: actual,
      tamano,
      total: items.length,
      onPagina: (p: number) => {
        setPagina(p);
        arriba.current?.scrollIntoView({ block: "start", behavior: "smooth" });
      },
      onTamano: (t: number) => {
        setTamano(t);
        setPagina(1);
      },
    },
  };
}
