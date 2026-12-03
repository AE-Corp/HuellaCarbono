import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from "react";
import { AppState } from "react-native";
import { api, avisarSesionExpirada, ErrorApi } from "./api";
import { textos } from "./idioma";
import type { Sesion } from "./tipos";

type Valor = {
  usuario: Sesion | null;
  cargando: boolean;
  ingresar: (email: string, clave: string) => Promise<void>;
  salir: () => Promise<void>;
};

const Contexto = createContext<Valor | null>(null);

export class ClaveTemporalError extends Error {}

export function ProveedorSesion({ children }: { children: ReactNode }) {
  const [usuario, setUsuario] = useState<Sesion | null>(null);
  const [cargando, setCargando] = useState(true);

  // Al abrir la app se recupera la sesión guardada (cookie), si sigue vigente.
  useEffect(() => {
    api.yo()
      .then((s) => setUsuario(s.debeCambiarClave ? null : s))
      .catch(() => setUsuario(null))
      .finally(() => setCargando(false));
    avisarSesionExpirada(() => setUsuario(null));
    return () => avisarSesionExpirada(null);
  }, []);

  // Al volver la app al primer plano: nombre, rol y logo pueden haber cambiado en la web. Si la sesión ya no
  // vale, la API responde 401 y avisarSesionExpirada la cierra. Sin cambios se conserva el mismo objeto,
  // para no recargar las pantallas que dependen de él.
  const conSesion = usuario !== null;
  useEffect(() => {
    if (!conSesion) return;
    const suscripcion = AppState.addEventListener("change", (estado) => {
      if (estado !== "active") return;
      api.yo()
        .then((s) => setUsuario((actual) =>
          actual === null || s.debeCambiarClave ? null : JSON.stringify(actual) === JSON.stringify(s) ? actual : s))
        .catch(() => undefined);
    });
    return () => suscripcion.remove();
  }, [conSesion]);

  const ingresar = useCallback(async (email: string, clave: string) => {
    const s = await api.login(email, clave);
    if (s.debeCambiarClave) {
      // El cambio de contraseña temporal se hace en la web (la app móvil es solo para el trabajo de terreno).
      await api.salir().catch(() => undefined);
      throw new ClaveTemporalError(textos().sesion.claveTemporal);
    }
    setUsuario(s);
  }, []);

  const salir = useCallback(async () => {
    try {
      await api.salir();
    } catch (e) {
      if (!(e instanceof ErrorApi)) throw e;
    } finally {
      setUsuario(null);
    }
  }, []);

  const valor = useMemo(() => ({ usuario, cargando, ingresar, salir }), [usuario, cargando, ingresar, salir]);
  return <Contexto.Provider value={valor}>{children}</Contexto.Provider>;
}

export function useSesion(): Valor {
  const v = useContext(Contexto);
  if (!v) throw new Error("useSesion fuera de ProveedorSesion");
  return v;
}

// Administradores y analistas registran; revisores y auditores solo consultan (igual que la web).
export const puedeEscribir = (s: Sesion | null) => s?.rol === "admin" || s?.rol === "analista";
