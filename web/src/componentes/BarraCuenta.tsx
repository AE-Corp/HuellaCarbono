import { ROLES } from "../formato";
import { useSesion } from "../sesion";

// Barra superior para las pantallas con sesión. Con `minima` solo ofrece cerrar sesión
// (se usa cuando el usuario debe cambiar su contraseña temporal antes de continuar).
export function BarraCuenta({ minima = false }: { minima?: boolean }) {
  const { usuario, salir } = useSesion();
  if (!usuario) return null;

  return (
    <nav className="barra" aria-label="Cuenta">
      <p className="barra__quien">
        <strong>{usuario.nombre}</strong>
        <span>{usuario.organizacion.nombre}, {ROLES[usuario.rol].nombre}</span>
      </p>
      <ul className="barra__enlaces">
        {!minima && (
          <>
            <li><a className="barra__enlace" href="#/">Inicio</a></li>
            <li><a className="barra__enlace" href="#/inventario">Inventario</a></li>
            {usuario.rol === "admin" && (
              <>
                <li><a className="barra__enlace" href="#/instalaciones">Instalaciones</a></li>
                <li><a className="barra__enlace" href="#/usuarios">Usuarios</a></li>
              </>
            )}
            {(usuario.rol === "admin" || usuario.rol === "auditor") && (
              <li><a className="barra__enlace" href="#/historial">Historial</a></li>
            )}
            <li><a className="barra__enlace" href="#/cuenta">Mi cuenta</a></li>
          </>
        )}
        <li>
          <button
            type="button"
            className="barra__enlace barra__enlace--boton"
            onClick={async () => {
              await salir();
              window.location.hash = "#/";
            }}
          >
            Cerrar sesión
          </button>
        </li>
      </ul>
    </nav>
  );
}
