
import Ionicons from "@expo/vector-icons/Ionicons";
import { Redirect, Stack, router, useFocusEffect } from "expo-router";
import { useCallback, useEffect, useMemo, useState } from "react";
import { ActivityIndicator, Alert, FlatList, Pressable, RefreshControl, ScrollView, StyleSheet, Text, View } from "react-native";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import { Boton } from "@/componentes/Boton";
import { LogoOrganizacion } from "@/componentes/LogoOrganizacion";
import { MenuPrincipal } from "@/componentes/MenuPrincipal";
import { Mensaje } from "@/componentes/Mensaje";
import { api } from "@/lib/api";
import { ESTADOS, NOMBRE_ALCANCE, NOMBRE_ROL, fechaVisible, formatoCantidad, formatoKg, formatoTonelada, unidadVisible } from "@/lib/formato";
import { puedeEscribir, useSesion } from "@/lib/sesion";
import { useTema, type Tema } from "@/lib/tema";
import type { CodigoAlcance, Periodo, Registro, Resumen } from "@/lib/tipos";

const ALCANCES: CodigoAlcance[] = ["1", "2", "3"];

export default function Inventario() {
  const t = useTema();
  const insets = useSafeAreaInsets();
  const { usuario, cargando: cargandoSesion, salir } = useSesion();
  const escribe = puedeEscribir(usuario);
  const [menuAbierto, setMenuAbierto] = useState(false);

  const [periodos, setPeriodos] = useState<Periodo[]>([]);
  const [periodoId, setPeriodoId] = useState<number | null>(null);
  const [registros, setRegistros] = useState<Registro[]>([]);
  const [resumen, setResumen] = useState<Resumen | null>(null);
  const [sinFactor, setSinFactor] = useState<Set<number>>(new Set());
  const [cargando, setCargando] = useState(true);
  const [refrescando, setRefrescando] = useState(false);
  const [calculando, setCalculando] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [aviso, setAviso] = useState<string | null>(null);

  const periodo = periodos.find((p) => p.id === periodoId) ?? null;

  // Períodos: una vez por sesión. Se muestra el más reciente.
  useEffect(() => {
    if (!usuario) return;
    api.periodos()
      .then((ps) => {
        setPeriodos(ps);
        setPeriodoId((actual) => actual ?? ps[0]?.id ?? null);
        if (ps.length === 0) setCargando(false);
      })
      .catch((e) => { setError(e.message); setCargando(false); });
  }, [usuario]);

  const cargar = useCallback(async (id: number) => {
    try {
      const [rs, res] = await Promise.all([api.registros(id), api.resumen(id)]);
      setRegistros([...rs].sort((a, b) => b.id - a.id)); // los más nuevos primero
      setResumen(res);
      setError(null);
    } catch (e) {
      setError(e instanceof Error ? e.message : "No se pudo cargar el inventario.");
    } finally {
      setCargando(false);
      setRefrescando(false);
    }
  }, []);

  // Al volver de crear o editar un registro, la lista se actualiza sola.
  useFocusEffect(useCallback(() => {
    if (periodoId !== null) cargar(periodoId);
  }, [periodoId, cargar]));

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
        r.calculados === 1 ? "1 registro calculado." : `${r.calculados} registros calculados.`,
        r.sinFactor.length > 0 ? `${r.sinFactor.length} sin factor aplicable (revísalos en la web).` : "",
        r.errores.length > 0 ? `${r.errores.length} con error.` : "",
      ].filter(Boolean).join(" "));
      await cargar(periodo.id);
    } catch (e) {
      setError(e instanceof Error ? e.message : "No se pudo calcular.");
    } finally {
      setCalculando(false);
    }
  }

  function confirmarSalida() {
    Alert.alert("Cerrar sesión", "¿Quieres salir de tu cuenta en este teléfono?", [
      { text: "Cancelar", style: "cancel" },
      { text: "Salir", style: "destructive", onPress: () => { salir(); } },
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
            <Text style={{ color: t.tintaSuave, fontSize: 14 }}>Total {periodo.anio}</Text>
            <Insignia t={t} tono={periodo.bloqueado ? "alerta" : "ok"} texto={periodo.bloqueado ? "Cerrado" : "Abierto"} />
          </View>
          <Text style={[estilos.total, { color: t.tinta }]} accessibilityLabel={`${formatoTonelada(resumen?.totalTCo2e ?? 0)} toneladas de CO2 equivalente`}>
            {formatoTonelada(resumen?.totalTCo2e ?? 0)} <Text style={estilos.totalUnidad}>t CO₂e</Text>
          </Text>
          <BarraAlcances t={t} resumen={resumen} />
        </Tarjeta>
      )}

      {error ? <Mensaje tipo="error" texto={error} /> : null}
      {aviso ? <Mensaje tipo="ok" texto={aviso} /> : null}

      {escribe && periodo && !periodo.bloqueado && pendientes > 0 && (
        <Tarjeta t={t}>
          <Text style={{ color: t.tinta, fontSize: 15 }}>
            {pendientes === 1 ? "1 registro sin calcular." : `${pendientes} registros sin calcular.`} No se suman al total hasta calcular.
          </Text>
          <Boton texto="Calcular período" variante="secundario" onPress={calcular} cargando={calculando} />
        </Tarjeta>
      )}

      {registros.length > 0 && (
        <Text style={[estilos.seccion, { color: t.tinta }]}>Registros · {registros.length}</Text>
      )}
    </View>
  );

  return (
    <View style={{ flex: 1, backgroundColor: t.fondo}}>
      <Stack.Screen options={{
        title: periodo ? `Inventario ${periodo.anio}` : "Inventario",
        headerTitle: ({ children }) => (
          <View style={estilos.titulo} accessible accessibilityRole="header"
            accessibilityLabel={`${children}. Sesión de ${usuario.nombre}, ${NOMBRE_ROL[usuario.rol]}`}>
            <Text style={{ color: t.tinta, fontSize: 17, fontWeight: "700" }} numberOfLines={1}>{children}</Text>
            <Text style={{ color: t.tintaSuave, fontSize: 12 }} numberOfLines={1}>
              {usuario.nombre} · {NOMBRE_ROL[usuario.rol]}
            </Text>
          </View>
        ),
        headerLeft: () => <LogoOrganizacion organizacion={usuario.organizacion} />,
        headerRight: () => (
          <Pressable onPress={() => setMenuAbierto(true)} accessibilityRole="button" accessibilityLabel="Menú" hitSlop={12}>
            <Ionicons name="menu" size={26} color={t.tinta} />
          </Pressable>
        ),
      }} />

      <MenuPrincipal visible={menuAbierto} onCerrar={() => setMenuAbierto(false)} onSalir={confirmarSalida}
        onImportar={escribe && periodo && !periodo.bloqueado ? () => {
          setAviso(null);
          router.push({ pathname: "/importar", params: { periodoId: String(periodo.id), anio: String(periodo.anio) } });
        } : null} />

      {cargando ? (
        <Centro><ActivityIndicator color={t.tinta} /></Centro>
      ) : periodos.length === 0 ? (
        <View style={{ padding: 20, gap: 16 }}>
          {encabezado}
          <Mensaje tipo="aviso" texto="Tu organización todavía no tiene períodos. Un administrador puede crearlos en la versión web." />
        </View>
      ) : (
        <FlatList
          data={registros}
          keyExtractor={(r) => String(r.id)}
          ListHeaderComponent={encabezado}
          ListEmptyComponent={
            <Text style={{ color: t.tintaSuave, textAlign: "center", padding: 24, fontSize: 15 }}>
              {escribe ? "Este período no tiene registros. Agrega el primero con «Nuevo registro»." : "Este período no tiene registros."}
            </Text>
          }
          renderItem={({ item }) => (
            <TarjetaRegistro t={t} r={item} sinFactor={sinFactor.has(item.id)} onPress={() => abrir(item)} />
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
          <Boton texto="＋  Nuevo registro" onPress={() => abrir(null)} estilo={estilos.botonFlotante} />
        </View>
      )}
    </View>
  );
}

function TarjetaRegistro({ t, r, sinFactor, onPress }: { t: Tema; r: Registro; sinFactor: boolean; onPress: () => void }) {
  return (
    <Pressable onPress={onPress} accessibilityRole="button"
      accessibilityLabel={`${r.categoria}, ${formatoCantidad(r.cantidad)} ${unidadVisible(r.unidad)}, ${r.referenciaDoc ?? "sin documento"}`}
      style={({ pressed }) => [estilos.tarjeta, { backgroundColor: t.superficie, borderColor: t.linea }, pressed && { opacity: 0.85 }]}>
      <View style={estilos.filaEntre}>
        <View style={estilos.categoria}>
          <View style={[estilos.marca, { backgroundColor: t.alcance[r.alcance] }]} />
          <Text style={{ color: t.tinta, fontSize: 16, fontWeight: "600", flexShrink: 1 }} numberOfLines={1}>{r.categoria}</Text>
        </View>
        <Text style={{ color: t.tintaSuave, fontSize: 13 }}>{ESTADOS[r.estado] ?? r.estado}</Text>
      </View>
      <Text style={{ color: t.tintaSuave, fontSize: 14 }}>
        {r.referenciaDoc ?? "Sin documento"} · {fechaVisible(r.fechaInicio)}
      </Text>
      <View style={estilos.filaEntre}>
        <Text style={{ color: t.tinta, fontSize: 15 }}>{formatoCantidad(r.cantidad)} {unidadVisible(r.unidad)}</Text>
        {r.kgCo2e !== null ? (
          <Text style={{ color: t.tinta, fontSize: 15, fontWeight: "700" }}>{formatoKg(r.kgCo2e)} kg CO₂e</Text>
        ) : sinFactor ? (
          <Insignia t={t} tono="alerta" texto="Sin factor" />
        ) : (
          <Insignia t={t} tono="neutro" texto="Sin calcular" />
        )}
      </View>
    </Pressable>
  );
}

function BarraAlcances({ t, resumen }: { t: Tema; resumen: Resumen | null }) {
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
              <Text style={{ color: t.tinta, fontSize: 14 }}>{NOMBRE_ALCANCE[a]}</Text>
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
  insignia: { paddingHorizontal: 8, paddingVertical: 3, borderRadius: 999, borderWidth: 1 },
  flotante: { position: "absolute", left: 16, right: 16 },
  botonFlotante: { shadowColor: "#000", shadowOpacity: 0.2, shadowRadius: 8, shadowOffset: { width: 0, height: 4 }, elevation: 4 },
});
