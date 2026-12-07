
import Ionicons from "@expo/vector-icons/Ionicons";
import { Redirect, Stack, router, useFocusEffect } from "expo-router";
import { useCallback, useMemo, useRef, useState } from "react";
import { ActivityIndicator, Alert, AppState, FlatList, Pressable, RefreshControl, ScrollView, StyleSheet, Text, View } from "react-native";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import { Boton } from "@/componentes/Boton";
import { LogoOrganizacion } from "@/componentes/LogoOrganizacion";
import { MenuPrincipal } from "@/componentes/MenuPrincipal";
import { Mensaje } from "@/componentes/Mensaje";
import { api, type FormatoInforme } from "@/lib/api";
import { fechaVisible, formatoCantidad, formatoKg, formatoTonelada, unidadVisible } from "@/lib/formato";
import { textos, useTextos, type Textos } from "@/lib/idioma";
import { descargarInforme } from "@/lib/informe";
import { puedeEscribir, useSesion } from "@/lib/sesion";
import { useTema, type Tema } from "@/lib/tema";
import type { CodigoAlcance, Periodo, Registro, Resumen } from "@/lib/tipos";

const ALCANCES: CodigoAlcance[] = ["1", "2", "3"];
const INTERVALO_ACTUALIZACION = 30_000;

export default function Inventario() {
  const t = useTema();
  const tx = useTextos();
  const insets = useSafeAreaInsets();
  const { usuario, cargando: cargandoSesion, salir } = useSesion();
  const escribe = puedeEscribir(usuario);
  const [menuAbierto, setMenuAbierto] = useState(false);
  const botonMenu = (
    <Pressable onPress={() => setMenuAbierto(true)} accessibilityRole="button" accessibilityLabel={tx.menu.abrir} hitSlop={12}>
      <Ionicons name="menu" size={26} color={t.tinta} />
    </Pressable>
  );

  const [periodos, setPeriodos] = useState<Periodo[]>([]);
  const [periodoId, setPeriodoId] = useState<number | null>(null);
  const [registros, setRegistros] = useState<Registro[]>([]);
  const [resumen, setResumen] = useState<Resumen | null>(null);
  const [sinFactor, setSinFactor] = useState<Set<number>>(new Set());
  const [cargando, setCargando] = useState(true);
  const [refrescando, setRefrescando] = useState(false);
  const [calculando, setCalculando] = useState(false);
  const [descargando, setDescargando] = useState<FormatoInforme | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [aviso, setAviso] = useState<string | null>(null);

  const periodo = periodos.find((p) => p.id === periodoId) ?? null;

  // Período que se está mostrando: una respuesta que llega tarde de otro período se descarta.
  const periodoVisible = useRef(periodoId);
  periodoVisible.current = periodoId;

  // Sin período elegido (al entrar, o si la organización aún no tiene): se muestra el más reciente.
  const cargarPeriodos = useCallback(async () => {
    try {
      const ps = await api.periodos();
      if (periodoVisible.current !== null) return;
      setPeriodos(ps);
      setPeriodoId(ps[0]?.id ?? null);
      if (ps.length === 0) setCargando(false);
      setError(null);
    } catch (e) {
      setError(e instanceof Error ? e.message : textos().inventario.errorCargar);
      setCargando(false);
    } finally {
      setRefrescando(false);
    }
  }, []);

  // También recarga los períodos: en la web se pueden crear, cerrar o reabrir.
  const cargar = useCallback(async (id: number) => {
    try {
      const [ps, rs, res] = await Promise.all([api.periodos(), api.registros(id), api.resumen(id)]);
      if (periodoVisible.current !== id) return;
      setPeriodos(ps);
      if (!ps.some((p) => p.id === id)) { // lo eliminaron: se pasa al más reciente
        setPeriodoId(ps[0]?.id ?? null);
        return;
      }
      setRegistros([...rs].sort((a, b) => b.id - a.id)); // los más nuevos primero
      setResumen(res);
      setError(null);
    } catch (e) {
      if (periodoVisible.current === id) setError(e instanceof Error ? e.message : textos().inventario.errorCargar);
    } finally {
      if (periodoVisible.current === id) {
        setCargando(false);
        setRefrescando(false);
      }
    }
  }, []);

  // Mientras el inventario está a la vista se mantiene al día con lo que se cambie en la web:
  // al mostrarse (p. ej., al volver de un registro), al volver la app al primer plano y cada 30 s.
  const conSesion = usuario !== null;
  useFocusEffect(useCallback(() => {
    if (!conSesion) return;
    const actualizar = () => {
      if (AppState.currentState !== "active") return;
      if (periodoId === null) cargarPeriodos();
      else cargar(periodoId);
    };
    actualizar();
    const intervalo = setInterval(actualizar, INTERVALO_ACTUALIZACION);
    const suscripcion = AppState.addEventListener("change", (estado) => { if (estado === "active") actualizar(); });
    return () => {
      clearInterval(intervalo);
      suscripcion.remove();
    };
  }, [conSesion, periodoId, cargar, cargarPeriodos]));

  const pendientes = useMemo(
    () => registros.filter((r) => r.kgCo2e === null && !sinFactor.has(r.id)).length,
    [registros, sinFactor]);

  if (cargandoSesion) return <Centro><ActivityIndicator color={t.tinta} /></Centro>;
  if (!usuario) return <Redirect href="/ingresar" />;

  async function calcular() {
    if (!periodo) return;
    setCalculando(true);
    setAviso(null);
    try {
      const r = await api.calcular(periodo.id);
      setSinFactor(new Set(r.sinFactor));
      setAviso([
        tx.inventario.calculados(r.calculados),
        r.sinFactor.length > 0 ? tx.inventario.sinFactorAplicable(r.sinFactor.length) : "",
        r.errores.length > 0 ? tx.inventario.conError(r.errores.length) : "",
      ].filter(Boolean).join(" "));
      await cargar(periodo.id);
    } catch (e) {
      setError(e instanceof Error ? e.message : tx.inventario.errorCalcular);
    } finally {
      setCalculando(false);
    }
  }

  // El informe es el mismo de la web: lo que se ve en el inventario, con factores y fuentes.
  async function descargar(formato: FormatoInforme) {
    if (!periodo || descargando) return;
    setDescargando(formato);
    setAviso(null);
    setError(null);
    try {
      await descargarInforme(periodo.id, formato);
    } catch (e) {
      setError(e instanceof Error ? e.message : tx.informe.error);
    } finally {
      setDescargando(null);
    }
  }

  function confirmarSalida() {
    Alert.alert(tx.inventario.salirTitulo, tx.inventario.salirPregunta, [
      { text: tx.comun.cancelar, style: "cancel" },
      { text: tx.inventario.salir, style: "destructive", onPress: () => { salir(); } },
    ]);
  }

  function abrir(registro: Registro | null) {
    if (!periodo) return;
    setAviso(null);
    router.push({
      pathname: "/registro",
      params: { periodoId: String(periodo.id), anio: String(periodo.anio), bloqueado: String(periodo.bloqueado),
        ...(registro ? { id: String(registro.id) } : {}) },
    });
  }

  const encabezado = (
    <View style={estilos.encabezado}>

      {periodos.length > 1 && (
        <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerStyle={estilos.periodos}
          accessibilityRole="tablist">
          {periodos.map((p) => {
            const activo = p.id === periodoId;
            return (
              <Pressable key={p.id} accessibilityRole="tab" accessibilityState={{ selected: activo }}
                onPress={() => { setPeriodoId(p.id); setCargando(true); setSinFactor(new Set()); setAviso(null); }}
                style={[estilos.chip, { borderColor: activo ? t.accion : t.bordeCampo, backgroundColor: activo ? t.accion : "transparent" }]}>
                <Text style={{ color: activo ? t.accionTexto : t.tinta, fontWeight: "600", fontSize: 15 }}>{p.anio}</Text>
              </Pressable>
            );
          })}
        </ScrollView>
      )}

      {periodo && (
        <Tarjeta t={t}>
          <View style={estilos.filaEntre}>
            <Text style={{ color: t.tintaSuave, fontSize: 14 }}>{tx.inventario.total(periodo.anio)}</Text>
            <Insignia t={t} tono={periodo.bloqueado ? "alerta" : "ok"} texto={periodo.bloqueado ? tx.inventario.cerrado : tx.inventario.abierto} />
          </View>
          <Text style={[estilos.total, { color: t.tinta }]} accessibilityLabel={tx.inventario.totalAccesible(formatoTonelada(resumen?.totalTCo2e ?? 0))}>
            {formatoTonelada(resumen?.totalTCo2e ?? 0)} <Text style={estilos.totalUnidad}>t CO₂e</Text>
          </Text>
          <BarraAlcances t={t} tx={tx} resumen={resumen} />
        </Tarjeta>
      )}

      {error ? <Mensaje tipo="error" texto={error} /> : null}
      {aviso ? <Mensaje tipo="ok" texto={aviso} /> : null}
      {descargando && (
        <View style={estilos.descargando} accessibilityLiveRegion="polite">
          <ActivityIndicator color={t.tinta} />
          <Text style={{ color: t.tinta, fontSize: 15 }}>{tx.informe.preparando(descargando === "pdf" ? "PDF" : "Excel")}</Text>
        </View>
      )}

      {escribe && periodo && !periodo.bloqueado && pendientes > 0 && (
        <Tarjeta t={t}>
          <Text style={{ color: t.tinta, fontSize: 15 }}>
            {tx.inventario.pendientes(pendientes)}
          </Text>
          <Boton texto={tx.inventario.calcular} variante="secundario" onPress={calcular} cargando={calculando} />
        </Tarjeta>
      )}

      {registros.length > 0 && (
        <Text style={[estilos.seccion, { color: t.tinta }]}>{tx.inventario.registros(registros.length)}</Text>
      )}
    </View>
  );

  return (
    <View style={{ flex: 1, backgroundColor: t.fondo}}>
      <Stack.Screen options={{
        title: periodo ? tx.inventario.tituloAnio(periodo.anio) : tx.pantallas.inventario,
        headerTitle: ({ children }) => (
          <View style={estilos.titulo} accessible accessibilityRole="header"
            accessibilityLabel={tx.inventario.sesionDe(String(children), usuario.nombre, tx.roles[usuario.rol])}>
            <Text style={{ color: t.tinta, fontSize: 17, fontWeight: "700" }} numberOfLines={1}>{children}</Text>
            <Text style={{ color: t.tintaSuave, fontSize: 12 }} numberOfLines={1}>
              {usuario.nombre} · {tx.roles[usuario.rol]}
            </Text>
          </View>
        ),
        headerLeft: () => <LogoOrganizacion organizacion={usuario.organizacion} />,
        // En iOS 26 la cabecera envuelve cada elemento en un fondo de cristal redondo; el logo va sin él.
        unstable_headerLeftItems: () => [{
          type: "custom",
          element: <LogoOrganizacion organizacion={usuario.organizacion} />,
          hidesSharedBackground: true,
        }],
        headerRight: () => botonMenu,
        unstable_headerRightItems: () => [{ type: "custom", element: botonMenu, hidesSharedBackground: true }],
      }} />

      <MenuPrincipal visible={menuAbierto} onCerrar={() => setMenuAbierto(false)} onSalir={confirmarSalida}
        onDescargar={periodo ? descargar : null}
        onImportar={escribe && periodo && !periodo.bloqueado ? () => {
          setAviso(null);
          router.push({ pathname: "/importar", params: { periodoId: String(periodo.id), anio: String(periodo.anio) } });
        } : null} />

      {cargando ? (
        <Centro><ActivityIndicator color={t.tinta} /></Centro>
      ) : periodos.length === 0 ? (
        <View style={{ padding: 20, gap: 16 }}>
          {encabezado}
          <Mensaje tipo="aviso" texto={tx.inventario.sinPeriodos} />
        </View>
      ) : (
        <FlatList
          data={registros}
          keyExtractor={(r) => String(r.id)}
          ListHeaderComponent={encabezado}
          ListEmptyComponent={
            <Text style={{ color: t.tintaSuave, textAlign: "center", padding: 24, fontSize: 15 }}>
              {escribe ? tx.inventario.vacioConPermiso : tx.inventario.vacio}
            </Text>
          }
          renderItem={({ item }) => (
            <TarjetaRegistro t={t} tx={tx} r={item} sinFactor={sinFactor.has(item.id)} onPress={() => abrir(item)} />
          )}
          ItemSeparatorComponent={() => <View style={{ height: 10 }} />}
          contentContainerStyle={{ padding: 16, paddingBottom: insets.bottom + (escribe ? 110 : 24) }}
          refreshControl={
            <RefreshControl refreshing={refrescando} tintColor={t.tinta}
              onRefresh={() => { if (periodoId !== null) { setRefrescando(true); cargar(periodoId); } }} />
          }
        />
      )}

      {escribe && periodo && !periodo.bloqueado && (
        <View style={[estilos.flotante, { bottom: insets.bottom + 16 }]}>
          <Boton texto={tx.inventario.nuevo} onPress={() => abrir(null)} estilo={estilos.botonFlotante} />
        </View>
      )}
    </View>
  );
}

function TarjetaRegistro({ t, tx, r, sinFactor, onPress }: { t: Tema; tx: Textos; r: Registro; sinFactor: boolean; onPress: () => void }) {
  return (
    <Pressable onPress={onPress} accessibilityRole="button"
      accessibilityLabel={`${r.categoria}, ${formatoCantidad(r.cantidad)} ${unidadVisible(r.unidad)}, ${r.referenciaDoc ?? tx.inventario.sinDocumento}`}
      style={({ pressed }) => [estilos.tarjeta, { backgroundColor: t.superficie, borderColor: t.linea }, pressed && { opacity: 0.85 }]}>
      <View style={estilos.filaEntre}>
        <View style={estilos.categoria}>
          <View style={[estilos.marca, { backgroundColor: t.alcance[r.alcance] }]} />
          <Text style={{ color: t.tinta, fontSize: 16, fontWeight: "600", flexShrink: 1 }} numberOfLines={1}>{r.categoria}</Text>
        </View>
        <Text style={{ color: t.tintaSuave, fontSize: 13 }}>{tx.estados[r.estado] ?? r.estado}</Text>
      </View>
      <Text style={{ color: t.tintaSuave, fontSize: 14 }}>
        {r.referenciaDoc ?? tx.inventario.sinDocumento} · {fechaVisible(r.fechaInicio)}
      </Text>
      <View style={estilos.filaEntre}>
        <Text style={{ color: t.tinta, fontSize: 15 }}>{formatoCantidad(r.cantidad)} {unidadVisible(r.unidad)}</Text>
        {r.kgCo2e !== null ? (
          <Text style={{ color: t.tinta, fontSize: 15, fontWeight: "700" }}>{formatoKg(r.kgCo2e)} kg CO₂e</Text>
        ) : sinFactor ? (
          <Insignia t={t} tono="alerta" texto={tx.inventario.sinFactor} />
        ) : (
          <Insignia t={t} tono="neutro" texto={tx.inventario.sinCalcular} />
        )}
      </View>
    </Pressable>
  );
}

function BarraAlcances({ t, tx, resumen }: { t: Tema; tx: Textos; resumen: Resumen | null }) {
  const total = resumen?.totalTCo2e ?? 0;
  const valor = (a: CodigoAlcance) => resumen?.porAlcance.find((p) => p.alcance === a)?.tCo2e ?? 0;
  return (
    <View style={{ gap: 10 }}>
      <View style={[estilos.barra, { backgroundColor: t.linea }]}>
        {total > 0 && ALCANCES.map((a) => valor(a) > 0 && (
          <View key={a} style={{ flex: valor(a), backgroundColor: t.alcance[a] }} />
        ))}
      </View>
      <View style={{ gap: 6 }}>
        {ALCANCES.map((a) => (
          <View key={a} style={estilos.filaEntre}>
            <View style={estilos.categoria}>
              <View style={[estilos.marca, { backgroundColor: t.alcance[a] }]} />
              <Text style={{ color: t.tinta, fontSize: 14 }}>{tx.alcances[a]}</Text>
            </View>
            <Text style={{ color: t.tinta, fontSize: 14, fontVariant: ["tabular-nums"] }}>{formatoTonelada(valor(a))} t</Text>
          </View>
        ))}
      </View>
    </View>
  );
}

function Insignia({ t, tono, texto }: { t: Tema; tono: "ok" | "alerta" | "neutro"; texto: string }) {
  const fondo = tono === "ok" ? t.okFondo : tono === "alerta" ? t.alertaFondo : t.fondo;
  return (
    <View style={[estilos.insignia, { backgroundColor: fondo, borderColor: t.linea }]}>
      <Text style={{ color: tono === "alerta" ? t.alerta : t.tinta, fontSize: 12, fontWeight: "600" }}>{texto}</Text>
    </View>
  );
}

function Tarjeta({ t, children }: { t: Tema; children: React.ReactNode }) {
  return <View style={[estilos.tarjeta, { backgroundColor: t.superficie, borderColor: t.linea }]}>{children}</View>;
}

function Centro({ children }: { children: React.ReactNode }) {
  return <View style={{ flex: 1, alignItems: "center", justifyContent: "center" }}>{children}</View>;
}

const estilos = StyleSheet.create({
  encabezado: { gap: 14, marginBottom: 12 },
  titulo: { alignItems: "center", maxWidth: 240 },
  periodos: { gap: 8 },
  chip: { paddingHorizontal: 16, minHeight: 40, justifyContent: "center", borderRadius: 20, borderWidth: 1 },
  tarjeta: { borderWidth: 1, borderRadius: 14, padding: 16, gap: 10 },
  filaEntre: { flexDirection: "row", alignItems: "center", justifyContent: "space-between", gap: 12 },
  categoria: { flexDirection: "row", alignItems: "center", gap: 8, flexShrink: 1 },
  marca: { width: 10, height: 10, borderRadius: 5 },
  total: { fontSize: 36, fontWeight: "800", fontVariant: ["tabular-nums"] },
  totalUnidad: { fontSize: 18, fontWeight: "600" },
  barra: { height: 10, borderRadius: 5, overflow: "hidden", flexDirection: "row" },
  seccion: { fontSize: 17, fontWeight: "700", marginTop: 6 },
  descargando: { flexDirection: "row", alignItems: "center", gap: 10 },
  insignia: { paddingHorizontal: 8, paddingVertical: 3, borderRadius: 999, borderWidth: 1 },
  flotante: { position: "absolute", left: 16, right: 16 },
  botonFlotante: { shadowColor: "#000", shadowOpacity: 0.2, shadowRadius: 8, shadowOffset: { width: 0, height: 4 }, elevation: 4 },
});
