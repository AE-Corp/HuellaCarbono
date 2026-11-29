import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from "react";
import { api } from "./api";
import type { NuevaCuenta, Sesion } from "./tipos";

type Valor = {
  usuario: Sesion | null;
  cargando: boolean;
  ingresar: (email: string, clave: string) => Promise<void>;
  registrar: (datos: NuevaCuenta) => Promise<void>;
  salir: () => Promise<void>;
  actualizar: () => Promise<void>;
};

const Contexto = createContext<Valor | null>(null);

export function ProveedorSesion({ children }: { children: ReactNode }) {
  const [usuario, setUsuario] = useState<Sesion | null>(null);
  const [cargando, setCargando] = useState(true);

  const actualizar = useCallback(async () => {
    try {
      setUsuario(await api.yo());
    } catch {
      setUsuario(null);
    }
  }, []);

  useEffect(() => {
    actualizar().finally(() => setCargando(false));
    // La API avisa cuando la sesión venció o fue invalidada (por ejemplo, cambio de contraseña o de rol).
    const alExpirar = () => setUsuario(null);
    window.addEventListener("sesion-expirada", alExpirar);
    return () => window.removeEventListener("sesion-expirada", alExpirar);
  }, [actualizar]);

  const valor = useMemo<Valor>(
    () => ({
      usuario,
      cargando,
      actualizar,
      ingresar: async (email, clave) => setUsuario(await api.login(email, clave)),
      registrar: async (datos) => setUsuario(await api.registro(datos)),
      salir: async () => {
        try {
          await api.salir();
        } finally {
          setUsuario(null);
        }
      },
    }),
    [usuario, cargando, actualizar],
  );

  return <Contexto.Provider value={valor}>{children}</Contexto.Provider>;
}

export function useSesion(): Valor {
  const valor = useContext(Contexto);
  if (!valor) throw new Error("useSesion debe usarse dentro de ProveedorSesion");
  return valor;
}
