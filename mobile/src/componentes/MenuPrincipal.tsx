import Ionicons from "@expo/vector-icons/Ionicons";
import { useRef } from "react";
import { Modal, Platform, Pressable, StyleSheet, Text, View } from "react-native";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import { usePreferenciaTema, type PreferenciaTema } from "@/lib/preferenciaTema";
import { useTema } from "@/lib/tema";

const TEMAS: { valor: PreferenciaTema; texto: string; icono: keyof typeof Ionicons.glyphMap }[] = [
  { valor: "sistema", texto: "Sistema", icono: "phone-portrait-outline" },
  { valor: "claro", texto: "Claro", icono: "sunny-outline" },
  { valor: "oscuro", texto: "Oscuro", icono: "moon-outline" },
];

type Props = {
  visible: boolean;
  onCerrar: () => void;
  // null: la opción no se muestra (sin permiso de escritura o período cerrado).
  onImportar: (() => void) | null;
  onSalir: () => void;
};

// Menú del encabezado (botón hamburguesa): tema, importar registros y cerrar sesión.
export function MenuPrincipal({ visible, onCerrar, onImportar, onSalir }: Props) {
  const t = useTema();
  const insets = useSafeAreaInsets();
  const [tema, setTema] = usePreferenciaTema();

  // La acción corre cuando el menú ya se cerró: en iOS, una alerta o pantalla abierta mientras el Modal
  // se está cerrando no llega a mostrarse. Android no espera la animación.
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
      <Pressable style={estilos.velo} onPress={onCerrar} accessibilityLabel="Cerrar menú" accessibilityRole="button" />
      <View style={[estilos.panel, { top: insets.top + 52, backgroundColor: t.superficie, borderColor: t.linea }]}
        accessibilityViewIsModal>
        <Text style={[estilos.titulo, { color: t.tintaSuave }]}>Apariencia</Text>
        <View style={[estilos.segmentos, { backgroundColor: t.fondo, borderColor: t.linea }]} accessibilityRole="radiogroup">
          {TEMAS.map((o) => {
            const activo = tema === o.valor;
            return (
              <Pressable key={o.valor} onPress={() => setTema(o.valor)} accessibilityRole="radio"
                accessibilityState={{ checked: activo }} accessibilityLabel={`Tema ${o.texto}`}
                style={[estilos.segmento, activo && { backgroundColor: t.superficie, borderColor: t.bordeCampo }]}>
                <Ionicons name={o.icono} size={18} color={activo ? t.tinta : t.tintaSuave} />
                <Text style={{ color: activo ? t.tinta : t.tintaSuave, fontSize: 13, fontWeight: activo ? "600" : "400" }}>
                  {o.texto}
                </Text>
              </Pressable>
            );
          })}
        </View>

        <View style={[estilos.separador, { backgroundColor: t.linea }]} />

        {onImportar && (
          <Opcion icono="document-attach-outline" texto="Importar Excel o CSV" onPress={elegir(onImportar)} />
        )}
        <Opcion icono="log-out-outline" texto="Cerrar sesión" onPress={elegir(onSalir)} />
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
  separador: { height: StyleSheet.hairlineWidth, marginVertical: 6 },
  opcion: { flexDirection: "row", alignItems: "center", gap: 12, minHeight: 48, paddingHorizontal: 8, borderRadius: 8 },
});
