import { useEffect, useState } from "react";
import Analisis from "./Analisis";
import Conexiones from "./Conexiones";
import Cuenta from "./Cuenta";
import Historial from "./Historial";
import { Inicio } from "./componentes/Inicio";
import Ingresar from "./Ingresar";
import Factores from "./Factores";
import Instalaciones from "./Instalaciones";
import Inventario from "./Inventario";
import Registro from "./Registro";
import Reglas from "./Reglas";
import { useSesion } from "./sesion";
import Usuarios from "./Usuarios";

function useRuta() {
  const [ruta, setRuta] = useState(window.location.hash || "#/");
  useEffect(() => {
    const alCambiar = () => setRuta(window.location.hash || "#/");
    window.addEventListener("hashchange", alCambiar);
    return () => window.removeEventListener("hashchange", alCambiar);
  }, []);
  return ruta;
}

function Redirigir({ a }: { a: string }) {
  useEffect(() => {
    window.location.hash = a;
  }, [a]);
  return null;
}

const TITULOS: Record<string, string> = {
  "#/ingresar": "Ingresar",
  "#/registro": "Crear una cuenta",
  "#/inventario": "Panel del inventario",
  "#/analisis": "Análisis de emisiones",
  "#/instalaciones": "Instalaciones",
  "#/factores": "Factores de emisión",
  "#/usuarios": "Usuarios",
  "#/conexiones": "Conexiones con herramientas",
  "#/reglas": "Reglas de facturas",
  "#/historial": "Historial de cambios",
  "#/cuenta": "Mi cuenta",
};

export default function App() {
  const ruta = useRuta();
  const { usuario, cargando } = useSesion();

  useEffect(() => {
    document.title = TITULOS[ruta] ?? "Inventario de emisiones: huella de carbono por alcance";
    window.scrollTo(0, 0);
  }, [ruta]);

  if (cargando) {
    return (
      <div className="pagina">
        <p className="vacio">Cargando…</p>
      </div>
    );
  }


  if (usuario?.debeCambiarClave) return <Cuenta />;

  switch (ruta) {
    case "#/ingresar":
      return usuario ? <Redirigir a="#/inventario" /> : <Ingresar />;
    case "#/registro":
      return usuario ? <Redirigir a="#/inventario" /> : <Registro />;
    case "#/inventario":
      return usuario ? <Inventario /> : <Redirigir a="#/ingresar" />;
    case "#/analisis":
      return usuario ? <Analisis /> : <Redirigir a="#/ingresar" />;
    case "#/instalaciones":
      return usuario?.rol === "admin" ? <Instalaciones /> : <Redirigir a={usuario ? "#/inventario" : "#/ingresar"} />;
    case "#/factores":
      return usuario?.rol === "admin" ? <Factores /> : <Redirigir a={usuario ? "#/inventario" : "#/ingresar"} />;
    case "#/usuarios":
      return usuario?.rol === "admin" ? <Usuarios /> : <Redirigir a={usuario ? "#/inventario" : "#/ingresar"} />;
    case "#/conexiones":
      return usuario?.rol === "admin" ? <Conexiones /> : <Redirigir a={usuario ? "#/inventario" : "#/ingresar"} />;
    case "#/reglas":
      return usuario?.rol === "admin" ? <Reglas /> : <Redirigir a={usuario ? "#/inventario" : "#/ingresar"} />;
    case "#/historial":
      return usuario?.rol === "admin" || usuario?.rol === "auditor"
        ? <Historial />
        : <Redirigir a={usuario ? "#/inventario" : "#/ingresar"} />;
    case "#/cuenta":
      return usuario ? <Cuenta /> : <Redirigir a="#/ingresar" />;
    default:
      // La página informativa es solo para visitantes: con sesión, el inicio es el inventario.
      return usuario ? <Redirigir a="#/inventario" /> : <Inicio />;
  }
}
