import { Stack, router, useLocalSearchParams } from "expo-router";
import { useEffect, useMemo, useState } from "react";
import { ActivityIndicator, Alert, KeyboardAvoidingView, Platform, Pressable, ScrollView, StyleSheet, Text, View } from "react-native";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import { Boton } from "@/componentes/Boton";
import { Campo } from "@/componentes/Campo";
import { Mensaje } from "@/componentes/Mensaje";
import { Selector } from "@/componentes/Selector";
import { api } from "@/lib/api";
import { fechaVisible, formatoKg, isoDesdeFecha, leerCantidad, mascaraFecha, NOMBRE_ALCANCE, unidadVisible } from "@/lib/formato";
import { puedeEscribir, useSesion } from "@/lib/sesion";
import { useTema } from "@/lib/tema";
import type { Categoria, Instalacion, Registro, UnidadesAplicables } from "@/lib/tipos";

const EDITABLES = ["borrador", "revisado"];

const MOTIVOS: Record<string, string> = {
  categoria: "Esta categoría no tiene factores de emisión: el registro no se podrá calcular.",
  region: "No hay factor de esta categoría para la región de la instalación.",
  fecha: "Ningún factor de esta categoría está vigente en la fecha de inicio.",
};

export default function FormRegistro() {
  const t = useTema();
  const insets = useSafeAreaInsets();
  const { usuario } = useSesion();
  const params = useLocalSearchParams<{ periodoId: string; anio: string; bloqueado: string; id?: string }>();
  const periodoId = Number(params.periodoId);
  const anio = Number(params.anio);
  const idRegistro = params.id ? Number(params.id) : null;

  const [instalaciones, setInstalaciones] = useState<Instalacion[]>([]);
  const [categorias, setCategorias] = useState<Categoria[]>([]);
  const [registro, setRegistro] = useState<Registro | null>(null);
  const [cargando, setCargando] = useState(true);

  const [instalacionId, setInstalacionId] = useState<number | null>(null);
  const [categoriaId, setCategoriaId] = useState<number | null>(null);
  const [inicio, setInicio] = useState(`01/01/${anio}`);
  const [fin, setFin] = useState(`31/01/${anio}`);
  const [cantidad, setCantidad] = useState("");
  const [unidad, setUnidad] = useState<string | null>(null);
  const [documento, setDocumento] = useState("");
  const [aplicables, setAplicables] = useState<UnidadesAplicables | null>(null);

  const [enviando, setEnviando] = useState(false);
  const [error, setError] = useState<string | null>(null);

  // Datos de referencia y, si se edita, el registro.
  useEffect(() => {
    Promise.all([api.instalaciones(), api.categorias(), idRegistro ? api.registros(periodoId) : Promise.resolve([])])
      .then(([is, cs, rs]) => {
        setInstalaciones(is);
        setCategorias(cs);
        const r = rs.find((x) => x.id === idRegistro) ?? null;
        setRegistro(r);
        if (r) {
          setInstalacionId(r.instalacionId);
          setCategoriaId(r.categoriaId);
          setInicio(fechaVisible(r.fechaInicio));
          setFin(fechaVisible(r.fechaFin));
          setCantidad(String(r.cantidad).replace(".", ","));
          setUnidad(r.unidad.toLowerCase());
          setDocumento(r.referenciaDoc ?? "");
        } else {
          if (is.length === 1) setInstalacionId(is[0].id);
        }
      })
      .catch((e) => setError(e.message))
      .finally(() => setCargando(false));
  }, [idRegistro, periodoId]);

  // Unidades con factor aplicable: dependen de la categoría, la región de la instalación y la fecha de inicio.
  const isoInicio = isoDesdeFecha(inicio);
  useEffect(() => {
    if (!categoriaId || !instalacionId || !isoInicio) { setAplicables(null); return; }
    let cancelado = false;
    api.unidadesAplicables(categoriaId, instalacionId, isoInicio)
      .then((a) => {
        if (cancelado) return;
        setAplicables(a);
        // Si la unidad elegida ya no aplica, se propone la primera que sí.
        setUnidad((u) => (u && a.unidades.includes(u) ? u : a.unidades[0] ?? u));
      })
      .catch(() => { if (!cancelado) setAplicables(null); });
    return () => { cancelado = true; };
  }, [categoriaId, instalacionId, isoInicio]);

  const bloqueado = params.bloqueado === "true";
  const editable = puedeEscribir(usuario) && !bloqueado && (registro === null || EDITABLES.includes(registro.estado));
  const titulo = idRegistro ? (editable ? "Editar registro" : "Registro") : "Nuevo registro";

  const opcionesCategoria = useMemo(() =>
    [...categorias].sort((a, b) => a.alcance.localeCompare(b.alcance) || a.nombre.localeCompare(b.nombre))
      .map((c) => ({ valor: c.id, texto: c.nombre, detalle: NOMBRE_ALCANCE[c.alcance], color: t.alcance[c.alcance] })),
  [categorias, t]);

  async function guardar() {
    setError(null);
    const isoFin = isoDesdeFecha(fin);
    const valor = leerCantidad(cantidad);
    if (!instalacionId || !categoriaId) return setError("Elige la instalación y la categoría.");
    if (!isoInicio || !isoFin) return setError("Escribe las fechas como dd/mm/aaaa, por ejemplo 01/03/" + anio + ".");
    if (isoFin < isoInicio) return setError("La fecha de término no puede ser anterior a la de inicio.");
    if (valor === null || valor <= 0) return setError("La cantidad debe ser un número mayor que cero.");
    if (!unidad) return setError("Elige la unidad.");

    const datos = {
      instalacionId, categoriaId, fechaInicio: isoInicio, fechaFin: isoFin, cantidad: valor, unidad,
      referenciaDoc: documento.trim() || null,
    };
    setEnviando(true);
    try {
      if (idRegistro) await api.editarRegistro(idRegistro, datos);
      else await api.crearRegistro(periodoId, datos);
      router.back();
    } catch (e) {
      setError(e instanceof Error ? e.message : "No se pudo guardar el registro.");
    } finally {
      setEnviando(false);
    }
  }

  function eliminar() {
    if (!registro) return;
    Alert.alert(
      "Eliminar registro",
      `Se eliminará ${registro.referenciaDoc ?? "este registro"}.` +
        (registro.kgCo2e !== null ? ` El total del período bajará ${formatoKg(registro.kgCo2e)} kg CO₂e.` : "") +
        " No se puede deshacer.",
      [
        { text: "Cancelar", style: "cancel" },
        {
          text: "Eliminar", style: "destructive", onPress: async () => {
            setEnviando(true);
            try {
              await api.eliminarRegistro(registro.id);
              router.back();
            } catch (e) {
              setError(e instanceof Error ? e.message : "No se pudo eliminar.");
              setEnviando(false);
            }
          },
        },
      ]);
  }

  if (cargando) {
    return (
      <View style={{ flex: 1, alignItems: "center", justifyContent: "center", backgroundColor: t.fondo }}>
        <Stack.Screen options={{ title: titulo }} />
        <ActivityIndicator color={t.tinta} />
      </View>
    );
  }

  return (
    <KeyboardAvoidingView style={{ flex: 1, backgroundColor: t.fondo }} behavior={Platform.OS === "ios" ? "padding" : undefined}
      keyboardVerticalOffset={Platform.OS === "ios" ? 60 : 0}>
      <Stack.Screen options={{ title: titulo }} />
      <ScrollView contentContainerStyle={[estilos.contenido, { paddingBottom: insets.bottom + 24 }]}
        keyboardShouldPersistTaps="handled">
        {!editable && (
          <Mensaje tipo="aviso" texto={
            !puedeEscribir(usuario) ? "Tu rol permite consultar, no modificar registros."
              : bloqueado ? "El período está cerrado y no admite cambios."
              : "Solo se pueden editar registros en borrador o revisados."} />
        )}

        <Selector etiqueta="Instalación" valor={instalacionId} deshabilitado={!editable}
          opciones={instalaciones.map((i) => ({ valor: i.id, texto: i.nombre, detalle: i.region ?? undefined }))}
          onCambio={setInstalacionId} />
        <Selector etiqueta="Categoría" valor={categoriaId} deshabilitado={!editable} opciones={opcionesCategoria}
          onCambio={setCategoriaId} />

        <View style={estilos.par}>
          <View style={{ flex: 1 }}>
            <Campo etiqueta="Desde" value={inicio} editable={editable} keyboardType="number-pad" placeholder="dd/mm/aaaa"
              maxLength={10} onChangeText={(v) => setInicio(mascaraFecha(v))} error={inicio.length === 10 && !isoInicio} />
          </View>
          <View style={{ flex: 1 }}>
            <Campo etiqueta="Hasta" value={fin} editable={editable} keyboardType="number-pad" placeholder="dd/mm/aaaa"
              maxLength={10} onChangeText={(v) => setFin(mascaraFecha(v))} error={fin.length === 10 && !isoDesdeFecha(fin)} />
          </View>
        </View>

        <Campo etiqueta="Cantidad" value={cantidad} editable={editable} keyboardType="decimal-pad" placeholder="0"
          onChangeText={setCantidad} />

        <View style={{ gap: 6 }}>
          <Text style={{ color: t.tinta, fontSize: 14, fontWeight: "600" }}>Unidad</Text>
          {aplicables && aplicables.unidades.length > 0 ? (
            <View style={estilos.unidades} accessibilityRole="radiogroup">
              {aplicables.unidades.map((u) => {
                const activa = u === unidad;
                return (
                  <Pressable key={u} disabled={!editable} onPress={() => setUnidad(u)}
                    accessibilityRole="radio" accessibilityState={{ checked: activa, disabled: !editable }}
                    style={[estilos.unidad, {
                      borderColor: activa ? t.accion : t.bordeCampo,
                      backgroundColor: activa ? t.accion : t.campo,
                    }]}>
                    <Text style={{ color: activa ? t.accionTexto : t.tinta, fontSize: 15, fontWeight: "600" }}>{unidadVisible(u)}</Text>
                  </Pressable>
                );
              })}
            </View>
          ) : (
            <Text style={{ color: aplicables?.motivo ? t.alerta : t.tintaSuave, fontSize: 14 }}>
              {aplicables?.motivo ? MOTIVOS[aplicables.motivo]
                : unidad ? unidadVisible(unidad)
                : "Elige instalación, categoría y fecha de inicio para ver las unidades."}
            </Text>
          )}
        </View>

        <Campo etiqueta="N.º de factura (opcional)" value={documento} editable={editable} autoCapitalize="characters"
          autoCorrect={false} maxLength={100} onChangeText={setDocumento} />

        {error ? <Mensaje tipo="error" texto={error} /> : null}

        {editable && (
          <View style={{ gap: 12, marginTop: 4 }}>
            <Boton texto={idRegistro ? "Guardar cambios" : "Agregar registro"} onPress={guardar} cargando={enviando} />
            {registro && <Boton texto="Eliminar registro" variante="peligro" onPress={eliminar} deshabilitado={enviando} />}
          </View>
        )}
      </ScrollView>
    </KeyboardAvoidingView>
  );
}

const estilos = StyleSheet.create({
  contenido: { padding: 20, gap: 18 },
  par: { flexDirection: "row", gap: 12 },
  unidades: { flexDirection: "row", flexWrap: "wrap", gap: 8 },
  unidad: { minWidth: 64, minHeight: 44, paddingHorizontal: 14, borderRadius: 22, borderWidth: 1, alignItems: "center", justifyContent: "center" },
});
