import { useEffect, useState } from "react";
import { api } from "../api";
import {
  formatoCantidad, formatoFactor, formatoFechaCorta, formatoFechaHora, formatoKg, unidadVisible,
} from "../formato";
import type { Evidencia, Registro, Trazabilidad } from "../tipos";
import { Dialogo } from "./Dialogo";
import { ListaEvidencias } from "./ListaEvidencias";

type Props = {
  // Registro a explicar; null cierra el diálogo.
  registro: Registro | null;
  onCerrar: () => void;
};

const METODO_ALCANCE2 = { ubicacion: "Basado en ubicación", mercado: "Basado en mercado" } as const;

// «¿De dónde sale?»: muestra la cuenta (cantidad × factor), el factor usado y su fuente con el enlace
// al documento oficial, para que cualquiera pueda verificar la cifra.
export function TrazabilidadRegistro({ registro, onCerrar }: Props) {
  const [datos, setDatos] = useState<Trazabilidad | null>(null);
  const [evidencias, setEvidencias] = useState<Evidencia[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!registro) return;
    let vigente = true;
    setDatos(null);
    setEvidencias(null);
    setError(null);
    api.trazabilidad(registro.id)
      .then((t) => { if (vigente) setDatos(t); })
      .catch((e) => { if (vigente) setError(e instanceof Error ? e.message : "No se pudo cargar el detalle."); });
    // El respaldo (factura) completa la verificación: de la cifra al factor oficial y al documento de origen.
    api.evidencias(registro.id)
      .then((e) => { if (vigente) setEvidencias(e); })
      .catch((e) => { if (vigente) setError(e instanceof Error ? e.message : "No se pudo cargar el respaldo."); });
    return () => { vigente = false; };
  }, [registro]);

  const nombre = registro ? (registro.referenciaDoc ?? `Registro ${registro.id}`) : "";

  return (
    <Dialogo abierto={registro !== null} onCerrar={onCerrar} titulo="¿De dónde sale?"
      descripcion={registro ? `${nombre} · ${registro.categoria}` : undefined}>
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      {!error && datos === null && <p className="vacio">Cargando…</p>}
      {datos && <Detalle t={datos} />}
      {datos && evidencias && (
        <section className="trazabilidad__respaldo" aria-labelledby="titulo-respaldo">
          <h3 id="titulo-respaldo" className="trazabilidad__subtitulo">Respaldo</h3>
          {evidencias.length === 0
            ? <p className="vacio">El registro no tiene archivos de respaldo adjuntos.</p>
            : <ListaEvidencias evidencias={evidencias} onError={setError} />}
        </section>
      )}
    </Dialogo>
  );
}

function Detalle({ t }: { t: Trazabilidad }) {
  const { registro, calculo, factor, fuente } = t;
  if (!calculo || !factor || !fuente) {
    return (
      <p className="vacio">
        Este registro aún no tiene un cálculo vigente. Usa «Calcular» en el período para obtener su emisión.
      </p>
    );
  }

  const unidadFactor = unidadVisible(factor.unidad);
  const convertido = registro.unidad.toLowerCase() !== factor.unidad.toLowerCase();
  const vigencia = factor.vigenteHasta
    ? `${formatoFechaCorta(factor.vigenteDesde)} – ${formatoFechaCorta(factor.vigenteHasta)}`
    : `Desde ${formatoFechaCorta(factor.vigenteDesde)}`;

  return (
    <div className="trazabilidad">
      <p className="trazabilidad__cuenta">
        <span>{formatoCantidad(calculo.cantidadNormalizada)} {unidadFactor}</span>
        <span aria-hidden="true"> × </span><span className="solo-lectores"> por </span>
        <span>{formatoFactor(factor.kgCo2e)} kg CO₂e/{unidadFactor}</span>
        <span aria-hidden="true"> = </span><span className="solo-lectores"> igual a </span>
        <strong>{formatoKg(calculo.kgCo2e)} kg CO₂e</strong>
      </p>
      {convertido && (
        <p className="ayuda">
          Registrado como {formatoCantidad(registro.cantidad)} {unidadVisible(registro.unidad)} y convertido
          a {unidadFactor}, la unidad del factor.
        </p>
      )}

      {fuente.sinVerificar && (
        <div className="mensaje mensaje--aviso" role="note">
          <strong>Factor sin verificar.</strong> Su fuente no enlaza a un documento oficial; confírmalo antes de
          reportar esta cifra.
        </div>
      )}

      <dl className="datos trazabilidad__datos">
        <div><dt>Factor</dt><dd>{factor.descripcion}</dd></div>
        <div>
          <dt>Origen</dt>
          <dd>{factor.propio ? "Factor propio de tu organización" : "Catálogo común"}</dd>
        </div>
        <div><dt>Región</dt><dd>{factor.region ?? "Global"}</dd></div>
        <div><dt>Vigencia</dt><dd>{vigencia}</dd></div>
        {calculo.metodoAlcance2 && (
          <div><dt>Método</dt><dd>{METODO_ALCANCE2[calculo.metodoAlcance2]}</dd></div>
        )}
        <div><dt>Fuente</dt><dd>{fuente.nombre} ({fuente.anio}), {fuente.version}</dd></div>
        <div>
          <dt>Documento</dt>
          <dd>
            {fuente.url ? (
              <a href={fuente.url} target="_blank" rel="noopener noreferrer" className="trazabilidad__enlace">
                Abrir documento de la fuente<span className="solo-lectores"> (se abre en otra pestaña)</span>
              </a>
            ) : (
              "Sin enlace"
            )}
          </dd>
        </div>
        <div><dt>Calculado</dt><dd>{formatoFechaHora(calculo.calculadoEn)}</dd></div>
      </dl>
    </div>
  );
}
