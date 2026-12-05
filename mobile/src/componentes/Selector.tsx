import { useState } from "react";
import { FlatList, Modal, Pressable, StyleSheet, Text, View } from "react-native";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import { useTextos } from "@/lib/idioma";
import { useTema } from "@/lib/tema";
import { estilos as estilosCampo } from "./Campo";

export type Opcion = { valor: number; texto: string; detalle?: string; color?: string };

type Props = {
  etiqueta: string;
  valor: number | null;
  opciones: Opcion[];
  onCambio: (valor: number) => void;
  placeholder?: string;
  deshabilitado?: boolean;
};

// Campo que abre una hoja con la lista de opciones (sin dependencias nativas: funciona en Expo Go).
export function Selector({ etiqueta, valor, opciones, onCambio, placeholder, deshabilitado }: Props) {
  const t = useTema();
  const tx = useTextos();
  const insets = useSafeAreaInsets();
  const [abierto, setAbierto] = useState(false);
  const elegida = opciones.find((o) => o.valor === valor);

  return (
    <View style={estilosCampo.campo}>
      <Text style={[estilosCampo.etiqueta, { color: t.tinta }]}>{etiqueta}</Text>
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={`${etiqueta}: ${elegida?.texto ?? tx.comun.sinElegir}`}
        disabled={deshabilitado}
        onPress={() => setAbierto(true)}
        style={[estilosCampo.entrada, estilos.disparador,
          { backgroundColor: t.campo, borderColor: t.bordeCampo, opacity: deshabilitado ? 0.6 : 1 }]}
      >
        {elegida?.color ? <View style={[estilos.marca, { backgroundColor: elegida.color }]} /> : null}
        <Text style={[estilos.valor, { color: elegida ? t.tinta : t.tintaSuave }]} numberOfLines={1}>
          {elegida?.texto ?? placeholder ?? tx.comun.elegir}
        </Text>
        <Text style={{ color: t.tintaSuave, fontSize: 18 }}>›</Text>
      </Pressable>

      <Modal visible={abierto} animationType="slide" transparent onRequestClose={() => setAbierto(false)}>
        <Pressable style={estilos.velo} onPress={() => setAbierto(false)} accessibilityLabel={tx.comun.cerrar} />
        <View style={[estilos.hoja, { backgroundColor: t.superficie, paddingBottom: insets.bottom + 12 }]}>
          <Text style={[estilos.titulo, { color: t.tinta }]}>{etiqueta}</Text>
          <FlatList
            data={opciones}
            keyExtractor={(o) => String(o.valor)}
            ItemSeparatorComponent={() => <View style={{ height: 1, backgroundColor: t.linea }} />}
            renderItem={({ item }) => (
              <Pressable
                accessibilityRole="button"
                accessibilityState={{ selected: item.valor === valor }}
                onPress={() => { onCambio(item.valor); setAbierto(false); }}
                style={({ pressed }) => [estilos.opcion, pressed && { backgroundColor: t.fondo }]}
              >
                {item.color ? <View style={[estilos.marca, { backgroundColor: item.color }]} /> : null}
                <View style={{ flex: 1 }}>
                  <Text style={[estilos.opcionTexto, { color: t.tinta }]}>{item.texto}</Text>
                  {item.detalle ? <Text style={{ color: t.tintaSuave, fontSize: 13 }}>{item.detalle}</Text> : null}
                </View>
                {item.valor === valor ? <Text style={{ color: t.tinta, fontSize: 18 }}>✓</Text> : null}
              </Pressable>
            )}
          />
        </View>
      </Modal>
    </View>
  );
}

const estilos = StyleSheet.create({
  disparador: { flexDirection: "row", alignItems: "center", gap: 10 },
  valor: { flex: 1, fontSize: 16 },
  marca: { width: 10, height: 10, borderRadius: 5 },
  velo: { flex: 1, backgroundColor: "rgba(11,20,17,0.45)" },
  hoja: { maxHeight: "70%", borderTopLeftRadius: 16, borderTopRightRadius: 16, paddingTop: 16 },
  titulo: { fontSize: 17, fontWeight: "700", paddingHorizontal: 20, paddingBottom: 8 },
  opcion: { flexDirection: "row", alignItems: "center", gap: 12, minHeight: 56, paddingHorizontal: 20, paddingVertical: 10 },
  opcionTexto: { fontSize: 16 },
});
