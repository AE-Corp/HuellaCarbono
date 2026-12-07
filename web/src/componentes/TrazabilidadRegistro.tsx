import { useEffect, useState } from "react";
import { api } from "../api";
import {
  formatoCantidad, formatoFactor, formatoFechaCorta, formatoFechaHora, formatoKg, unidadVisible,
} from "../formato";
import type { Evidencia, Registro, Trazabilidad } from "../tipos";
import { Dialogo } from "./Dialogo";
import { ListaEvidencias } from "./ListaEvidencias";
import { t } from "../i18n";

type Props = {
  // Registro a explicar; null cierra el diálogo.
  registro: Registro | null;
  onCerrar: () => void;
};

const METODO_ALCANCE2 = { ubicacion: t("Basado en ubicación"), mercado: t("Basado en mercado") } as const;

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
      .then((d) => { if (vigente) setDatos(d); })
      .catch((e) => { if (vigente) setError(e instanceof Error ? e.message : t("No se pudo cargar el detalle.")); });
    // El respaldo (factura) completa la verificación: de la cifra al factor oficial y al documento de origen.
    api.evidencias(registro.id)
      .then((e) => { if (vigente) setEvidencias(e); })
      .catch((e) => { if (vigente) setError(e instanceof Error ? e.message : t("No se pudo cargar el respaldo.")); });
    return () => { vigente = false; };
  }, [registro]);

  const nombre = registro ? (registro.referenciaDoc ?? t("Registro {id}", { id: registro.id })) : "";

  return (
    <Dialogo abierto={registro !== null} onCerrar={onCerrar} titulo={t("¿De dónde sale?")}
      descripcion={registro ? `${nombre} · ${registro.categoria}` : undefined}>
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      {!error && datos === null && <p className="vacio">{t("Cargando…")}</p>}
      {datos && <Detalle traza={datos} />}
      {datos && evidencias && (
        <section className="trazabilidad__respaldo" aria-labelledby="titulo-respaldo">
          <h3 id="titulo-respaldo" className="trazabilidad__subtitulo">{t("Respaldo")}</h3>
          {evidencias.length === 0
            ? <p className="vacio">{t("El registro no tiene archivos de respaldo adjuntos.")}</p>
            : <ListaEvidencias evidencias={evidencias} onError={setError} />}
        </section>
      )}
    </Dialogo>
  );
}

function Detalle({ traza }: { traza: Trazabilidad }) {
  const { registro, calculo, factor, fuente } = traza;
  if (!calculo || !factor || !fuente) {
    return (
      <p className="vacio">
        {t("Este registro aún no tiene un cálculo vigente. Usa «Calcular» en el período para obtener su emisión.")}
      </p>
    );
  }

  const unidadFactor = unidadVisible(factor.unidad);
  const convertido = registro.unidad.toLowerCase() !== factor.unidad.toLowerCase();
  const vigencia = factor.vigenteHasta
    ? `${formatoFechaCorta(factor.vigenteDesde)} – ${formatoFechaCorta(factor.vigenteHasta)}`
    : t("Desde {fecha}", { fecha: formatoFechaCorta(factor.vigenteDesde) });

  return (
    <div className="trazabilidad">
      <p className="trazabilidad__cuenta">
        <span>{formatoCantidad(calculo.cantidadNormalizada)} {unidadFactor}</span>
        <span aria-hidden="true"> × </span><span className="solo-lectores"> {t("por")} </span>
        <span>{formatoFactor(factor.kgCo2e)} kg CO₂e/{unidadFactor}</span>
        <span aria-hidden="true"> = </span><span className="solo-lectores"> {t("igual a")} </span>
        <strong>{formatoKg(calculo.kgCo2e)} kg CO₂e</strong>
      </p>
      {convertido && (
        <p className="ayuda">
          {t("Registrado como {cantidad} {unidad} y convertido a {unidadFactor}, la unidad del factor.", {
            cantidad: formatoCantidad(registro.cantidad), unidad: unidadVisible(registro.unidad), unidadFactor,
          })}
        </p>
      )}

      {fuente.sinVerificar && (
        <div className="mensaje mensaje--aviso" role="note">
          <strong>{t("Factor sin verificar.")}</strong> {t("Su fuente no enlaza a un documento oficial; confírmalo antes de reportar esta cifra.")}
        </div>
      )}

      <dl className="datos trazabilidad__datos">
        <div><dt>{t("Factor")}</dt><dd>{factor.descripcion}</dd></div>
        <div>
          <dt>{t("Origen")}</dt>
          <dd>{factor.propio ? t("Factor propio de tu organización") : t("Catálogo común")}</dd>
        </div>
        <div><dt>{t("Región")}</dt><dd>{factor.region ?? t("Global")}</dd></div>
        <div><dt>{t("Vigencia")}</dt><dd>{vigencia}</dd></div>
        {calculo.metodoAlcance2 && (
          <div><dt>{t("Método")}</dt><dd>{METODO_ALCANCE2[calculo.metodoAlcance2]}</dd></div>
        )}
        <div><dt>{t("Fuente")}</dt><dd>{fuente.nombre} ({fuente.anio}), {fuente.version}</dd></div>
        <div>
          <dt>{t("Documento")}</dt>
          <dd>
            {fuente.url ? (
              <a href={fuente.url} target="_blank" rel="noopener noreferrer" className="trazabilidad__enlace">
                {t("Abrir documento de la fuente")}<span className="solo-lectores"> {t("(se abre en otra pestaña)")}</span>
              </a>
            ) : (
              t("Sin enlace")
            )}
          </dd>
        </div>
        <div><dt>{t("Calculado")}</dt><dd>{formatoFechaHora(calculo.calculadoEn)}</dd></div>
      </dl>
    </div>
  );
}
