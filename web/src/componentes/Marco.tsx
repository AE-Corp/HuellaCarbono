import { useEffect, useState, type ReactNode } from "react";
import { ROLES } from "../formato";
import { useSesion } from "../sesion";
import type { Rol } from "../tipos";
import { Icono, type NombreIcono } from "./Icono";
import { LogoOrganizacion } from "./LogoOrganizacion";
import { Marca } from "./Marca";
import { SelectorIdioma } from "./SelectorIdioma";
import { SelectorTema } from "./SelectorTema";
import { t } from "../i18n";

type Enlace = { ruta: string; texto: string; icono: NombreIcono; roles?: Rol[] };

const SECCIONES: { titulo: string; enlaces: Enlace[] }[] = [
  {
    titulo: t("Inventario"),
    enlaces: [
      { ruta: "#/inventario", texto: t("Panel del inventario"), icono: "inventario" },
      { ruta: "#/analisis", texto: t("Análisis"), icono: "analisis" },
      { ruta: "#/historial", texto: t("Historial de cambios"), icono: "historial", roles: ["admin", "auditor"] },
    ],
  },
  {
    titulo: t("Organización"),
    enlaces: [
      { ruta: "#/instalaciones", texto: t("Instalaciones"), icono: "instalaciones", roles: ["admin"] },
      { ruta: "#/factores", texto: t("Factores de emisión"), icono: "factor", roles: ["admin"] },
      { ruta: "#/usuarios", texto: t("Usuarios"), icono: "usuarios", roles: ["admin"] },
      { ruta: "#/conexiones", texto: t("Conexiones"), icono: "traza", roles: ["admin"] },
      { ruta: "#/reglas", texto: t("Reglas de facturas"), icono: "calcular", roles: ["admin"] },
      { ruta: "#/entregas", texto: t("Facturas recibidas"), icono: "bandeja", roles: ["admin"] },
    ],
  },
];

// Estructura de las pantallas internas: navegación lateral (un menú desplegable en pantallas
// angostas) y el contenido de la página. `minima` oculta la navegación, para cuando la persona
// debe crear su contraseña antes de continuar.
export function Marco({ children, minima = false }: { children: ReactNode; minima?: boolean }) {
  const { usuario, salir } = useSesion();
  const [menuAbierto, setMenuAbierto] = useState(false);
  const ruta = (window.location.hash || "#/").split("?")[0];

  useEffect(() => {
    if (!menuAbierto) return;
    const alTeclear = (e: KeyboardEvent) => { if (e.key === "Escape") setMenuAbierto(false); };
    window.addEventListener("keydown", alTeclear);
    return () => window.removeEventListener("keydown", alTeclear);
  }, [menuAbierto]);

  if (!usuario) return null;

  const secciones = minima
    ? []
    : SECCIONES
        .map((s) => ({ ...s, enlaces: s.enlaces.filter((e) => !e.roles || e.roles.includes(usuario.rol)) }))
        .filter((s) => s.enlaces.length > 0);


  return (
    <div className={menuAbierto ? "marco marco--menu-abierto" : "marco"}>
      <a className="saltar" href="#contenido" onClick={(e) => {
        e.preventDefault();
        document.getElementById("contenido")?.focus();
      }}>{t("Saltar al contenido")}</a>

      <div className="marco__barra-movil">
        <Marca href="#/inventario" />
        {!minima && (
          <button type="button" className="boton-icono" aria-expanded={menuAbierto} aria-controls="navegacion"
            onClick={() => setMenuAbierto((a) => !a)}>
            <Icono nombre={menuAbierto ? "cerrar" : "menu"} />
            <span className="solo-lectores">{t("Menú")}</span>
          </button>
        )}
      </div>

      <div className="marco__velo" onClick={() => setMenuAbierto(false)} aria-hidden="true" />

      <aside id="navegacion" className="marco__lateral">
        <div className="marco__marca"><Marca href="#/inventario" /></div>

        <nav className="nav" aria-label={t("Principal")}>
          {secciones.map((s) => (
            <div key={s.titulo} className="nav__grupo">
              <p className="nav__titulo">{s.titulo}</p>
              <ul className="nav__lista">
                {s.enlaces.map((e) => (
                  <li key={e.ruta}>
                    <a className="nav__enlace" href={e.ruta} aria-current={ruta === e.ruta ? "page" : undefined}
                      onClick={() => setMenuAbierto(false)}>
                      <Icono nombre={e.icono} />
                      {e.texto}
                    </a>
                  </li>
                ))}
              </ul>
            </div>
          ))}
        </nav>

        <div className="marco__pie">
          <div className="marco__preferencias">
            <SelectorTema className="tema--lateral" />
            <SelectorIdioma />
          </div>
          <div className="perfil">
            <LogoOrganizacion logo={usuario.organizacion.logo} />
            <p className="perfil__datos">
              <strong>{usuario.nombre}</strong>
              <span>{usuario.organizacion.nombre} · {ROLES[usuario.rol].nombre}</span>
            </p>
          </div>
          <ul className="nav__lista">
            {!minima && (
              <li>
                <a className="nav__enlace" href="#/cuenta" aria-current={ruta === "#/cuenta" ? "page" : undefined}
                  onClick={() => setMenuAbierto(false)}>
                  <Icono nombre="cuenta" />
                  {t("Mi cuenta")}
                </a>
              </li>
            )}
            <li>
              <button type="button" className="nav__enlace" onClick={async () => {
                await salir();
                window.location.hash = "#/";
              }}>
                <Icono nombre="salir" />
                {t("Cerrar sesión")}
              </button>
            </li>
          </ul>
        </div>
      </aside>

      <main id="contenido" className="marco__contenido" tabIndex={-1}>
        {children}
      </main>
    </div>
  );
}
