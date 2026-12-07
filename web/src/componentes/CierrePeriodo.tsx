import { useEffect, useState, type FormEvent } from "react";
import { api } from "../api";
import { formatoTonelada } from "../formato";
import type { DiagnosticoCierre, Periodo } from "../tipos";
import { Dialogo } from "./Dialogo";
import { Icono } from "./Icono";
import { t } from "../i18n";

type Props = {
  periodo: Periodo;
  // Se llama con el nuevo estado tras cerrar o reabrir, junto con el aviso para mostrar en la página.
  onCambio: (bloqueado: boolean, aviso: string) => void;
};

// Solo para administradores: botón «Cerrar período» o «Reabrir período» con su diálogo de confirmación.
export function CierrePeriodo({ periodo, onCambio }: Props) {
  const [abierto, setAbierto] = useState(false);
  const cerrar = () => setAbierto(false);

  return (
    <>
      <button className="boton boton--secundario" type="button" onClick={() => setAbierto(true)}>
        <Icono nombre={periodo.bloqueado ? "abierto" : "candado"} />
        {periodo.bloqueado ? t("Reabrir período") : t("Cerrar período")}
      </button>
      <Dialogo abierto={abierto} onCerrar={cerrar}
        titulo={periodo.bloqueado ? t("Reabrir el período {anio}", { anio: periodo.anio }) : t("Cerrar el período {anio}", { anio: periodo.anio })}>
        {periodo.bloqueado ? (
          <FormReabrir periodo={periodo} onCancelar={cerrar}
            onListo={() => { cerrar(); onCambio(false, t("Período {anio} reabierto. La reapertura quedó en el historial de cambios.", { anio: periodo.anio })); }} />
        ) : (
          <FormCerrar periodo={periodo} onCancelar={cerrar}
            onListo={() => { cerrar(); onCambio(true, t("Período {anio} cerrado. Ya no admite registros, ediciones ni cálculos.", { anio: periodo.anio })); }} />
        )}
      </Dialogo>
    </>
  );
}

function FormCerrar({ periodo, onListo, onCancelar }: { periodo: Periodo; onListo: () => void; onCancelar: () => void }) {
  const [diagnostico, setDiagnostico] = useState<DiagnosticoCierre | null>(null);
  const [aceptado, setAceptado] = useState(false);
  const [enviando, setEnviando] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    api.diagnosticoCierre(periodo.id)
      .then(setDiagnostico)
      .catch((e) => setError(e instanceof Error ? e.message : t("No se pudo revisar el período.")));
  }, [periodo.id]);

  const advertencias = diagnostico?.advertencias ?? [];
  const faltaAceptar = advertencias.length > 0 && !aceptado;

  async function enviar(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setEnviando(true);
    try {
      await api.cerrarPeriodo(periodo.id, advertencias.length > 0);
      onListo();
    } catch (err) {
      setError(err instanceof Error ? err.message : t("No se pudo cerrar el período."));
    } finally {
      setEnviando(false);
    }
  }

  return (
    <form className="formulario" onSubmit={enviar}>
      <p>
        {t("Un período cerrado no admite registros nuevos, ediciones ni cálculos. Podrás reabrirlo indicando un motivo, que quedará en el historial de cambios.")}
      </p>

      {diagnostico === null && !error && <p className="vacio">{t("Revisando el período…")}</p>}

      {diagnostico && (
        <dl className="datos cierre__datos">
          <div><dt>{t("Registros")}</dt><dd>{diagnostico.registros}</dd></div>
          <div><dt>{t("Total calculado")}</dt><dd>{formatoTonelada(diagnostico.totalTCo2e)} tCO₂e</dd></div>
        </dl>
      )}

      {advertencias.length > 0 && (
        <div className="mensaje mensaje--aviso" role="status">
          <p><strong>{t("Antes de cerrar, revisa:")}</strong></p>
          <ul className="cierre__advertencias">
            {advertencias.map((a) => <li key={a}>{a}</li>)}
          </ul>
        </div>
      )}

      {advertencias.length > 0 && (
        <label className="campo campo--casilla">
          <input type="checkbox" checked={aceptado} onChange={(e) => setAceptado(e.target.checked)} />
          <span>{t("Entiendo las advertencias y quiero cerrar el período igual")}</span>
        </label>
      )}

      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}

      <div className="formulario__acciones">
        <button className="boton boton--ancho" type="submit" disabled={enviando || diagnostico === null || faltaAceptar}>
          {enviando ? t("Cerrando…") : t("Cerrar período")}
        </button>
        <button className="boton boton--secundario" type="button" onClick={onCancelar} disabled={enviando}>
          {t("Cancelar")}
        </button>
      </div>
    </form>
  );
}

function FormReabrir({ periodo, onListo, onCancelar }: { periodo: Periodo; onListo: () => void; onCancelar: () => void }) {
  const [motivo, setMotivo] = useState("");
  const [enviando, setEnviando] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function enviar(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setEnviando(true);
    try {
      await api.reabrirPeriodo(periodo.id, motivo.trim());
      onListo();
    } catch (err) {
      setError(err instanceof Error ? err.message : t("No se pudo reabrir el período."));
    } finally {
      setEnviando(false);
    }
  }

  return (
    <form className="formulario" onSubmit={enviar}>
      <p>
        {t("Al reabrirlo se podrán volver a agregar, editar y calcular registros. Ciérralo de nuevo cuando termines la corrección.")}
      </p>
      <label className="campo">
        <span>{t("Motivo de la reapertura")}</span>
        <textarea rows={3} value={motivo} onChange={(e) => setMotivo(e.target.value)} required minLength={5} maxLength={500}
          placeholder={t("Ej.: falta incluir la factura de electricidad de diciembre")} aria-describedby="ayuda-motivo" />
        <small id="ayuda-motivo" className="ayuda">{t("Queda en el historial de cambios, junto con tu nombre y la fecha.")}</small>
      </label>

      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}

      <div className="formulario__acciones">
        <button className="boton boton--ancho" type="submit" disabled={enviando || motivo.trim().length < 5}>
          {enviando ? t("Reabriendo…") : t("Reabrir período")}
        </button>
        <button className="boton boton--secundario" type="button" onClick={onCancelar} disabled={enviando}>
          {t("Cancelar")}
        </button>
      </div>
    </form>
  );
}
