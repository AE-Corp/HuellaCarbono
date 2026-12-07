import Ionicons from "@expo/vector-icons/Ionicons";
import { useRef } from "react";
import { Modal, Platform, Pressable, StyleSheet, Text, View } from "react-native";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import type { FormatoInforme } from "@/lib/api";
import { NOMBRE_IDIOMA, usePreferenciaIdioma, useTextos, type PreferenciaIdioma } from "@/lib/idioma";
import { usePreferenciaTema, type PreferenciaTema } from "@/lib/preferenciaTema";
import { useTema } from "@/lib/tema";

const TEMAS: { valor: PreferenciaTema; icono: keyof typeof Ionicons.glyphMap }[] = [
  { valor: "sistema", icono: "phone-portrait-outline" },
  { valor: "claro", icono: "sunny-outline" },
  { valor: "oscuro", icono: "moon-outline" },
];

const IDIOMAS: PreferenciaIdioma[] = ["sistema", "es", "en", "ko"];

type Props = {
  visible: boolean;
  onCerrar: () => void;
  // null: la opción no se muestra (sin permiso de escritura o período cerrado).
  onImportar: (() => void) | null;
  // null: no hay período para descargar.
  onDescargar: ((formato: FormatoInforme) => void) | null;
  onSalir: () => void;
};

export function MenuPrincipal({ visible, onCerrar, onImportar, onDescargar, onSalir }: Props) {
  const t = useTema();
  const insets = useSafeAreaInsets();
  const tx = useTextos();
  const [tema, setTema] = usePreferenciaTema();
  const [idioma, setIdioma] = usePreferenciaIdioma();

  const pendiente = useRef<(() => void) | null>(null);
  const elegir = (accion: () => void) => () => {
    if (Platform.OS === "ios") pendiente.current = accion;
    onCerrar();
    if (Platform.OS !== "ios") accion();
  };
  const alDescartar = () => {
    const accion = pendiente.current;
    pendiente.current = null;
    accion?.();
  };

  return (
    <Modal visible={visible} transparent animationType="fade" onRequestClose={onCerrar} onDismiss={alDescartar}>
      <Pressable style={estilos.velo} onPress={onCerrar} accessibilityLabel={tx.menu.cerrar} accessibilityRole="button" />
      <View style={[estilos.panel, { top: insets.top + 52, backgroundColor: t.superficie, borderColor: t.linea }]}
        accessibilityViewIsModal>
        <Text style={[estilos.titulo, { color: t.tintaSuave }]}>{tx.menu.apariencia}</Text>
        <View style={[estilos.segmentos, { backgroundColor: t.fondo, borderColor: t.linea }]} accessibilityRole="radiogroup">
          {TEMAS.map((o) => {
            const activo = tema === o.valor;
            const texto = tx.menu.temas[o.valor];
            return (
              <Pressable key={o.valor} onPress={() => setTema(o.valor)} accessibilityRole="radio"
                accessibilityState={{ checked: activo }} accessibilityLabel={tx.menu.tema(texto)}
                style={[estilos.segmento, activo && { backgroundColor: t.superficie, borderColor: t.bordeCampo }]}>
                <Ionicons name={o.icono} size={18} color={activo ? t.tinta : t.tintaSuave} />
                <Text style={{ color: activo ? t.tinta : t.tintaSuave, fontSize: 13, fontWeight: activo ? "600" : "400" }}>
                  {texto}
                </Text>
              </Pressable>
            );
          })}
        </View>

        <Text style={[estilos.titulo, { color: t.tintaSuave, marginTop: 6 }]}>{tx.menu.idioma}</Text>
        <View style={[estilos.segmentos, { backgroundColor: t.fondo, borderColor: t.linea }]} accessibilityRole="radiogroup"
          accessibilityLabel={tx.menu.idioma}>
          {IDIOMAS.map((valor) => {
            const activo = idioma === valor;
            const texto = valor === "sistema" ? tx.menu.idiomaSistema : NOMBRE_IDIOMA[valor];
            return (
              <Pressable key={valor} onPress={() => setIdioma(valor)} accessibilityRole="radio"
                accessibilityState={{ checked: activo }} accessibilityLanguage={valor === "sistema" ? undefined : valor}
                style={[estilos.segmento, estilos.segmentoTexto, activo && { backgroundColor: t.superficie, borderColor: t.bordeCampo }]}>
                <Text style={{ color: activo ? t.tinta : t.tintaSuave, fontSize: 13, fontWeight: activo ? "600" : "400" }}>
                  {texto}
                </Text>
              </Pressable>
            );
          })}
        </View>

        <View style={[estilos.separador, { backgroundColor: t.linea }]} />

        {onImportar && (
          <Opcion icono="document-attach-outline" texto={tx.menu.importar} onPress={elegir(onImportar)} />
        )}
        {onDescargar && (
          <>
            <Opcion icono="document-text-outline" texto={tx.menu.descargarPdf} onPress={elegir(() => onDescargar("pdf"))} />
            <Opcion icono="grid-outline" texto={tx.menu.descargarExcel} onPress={elegir(() => onDescargar("xlsx"))} />
          </>
        )}
        <Opcion icono="log-out-outline" texto={tx.menu.salir} onPress={elegir(onSalir)} />
      </View>
    </Modal>
  );
}

function Opcion({ icono, texto, onPress }: { icono: keyof typeof Ionicons.glyphMap; texto: string; onPress: () => void }) {
  const t = useTema();
  return (
    <Pressable onPress={onPress} accessibilityRole="button"
      style={({ pressed }) => [estilos.opcion, pressed && { backgroundColor: t.fondo }]}>
      <Ionicons name={icono} size={22} color={t.tinta} />
      <Text style={{ color: t.tinta, fontSize: 16 }}>{texto}</Text>
    </Pressable>
  );
}

const estilos = StyleSheet.create({
  velo: { ...StyleSheet.absoluteFill, backgroundColor: "rgba(0,0,0,0.3)" },
  panel: {
    position: "absolute", right: 12, width: 280, borderRadius: 14, borderWidth: 1, padding: 12, gap: 6,
    shadowColor: "#000", shadowOpacity: 0.2, shadowRadius: 12, shadowOffset: { width: 0, height: 6 }, elevation: 8,
  },
  titulo: { fontSize: 13, fontWeight: "600", paddingHorizontal: 4 },
  segmentos: { flexDirection: "row", borderRadius: 10, borderWidth: 1, padding: 3, gap: 2 },
  segmento: {
    flex: 1, alignItems: "center", gap: 2, paddingVertical: 8, borderRadius: 8, borderWidth: 1, borderColor: "transparent",
  },
  segmentoTexto: { justifyContent: "center", minHeight: 40 },
  separador: { height: StyleSheet.hairlineWidth, marginVertical: 6 },
  opcion: { flexDirection: "row", alignItems: "center", gap: 12, minHeight: 48, paddingHorizontal: 8, borderRadius: 8 },
});
