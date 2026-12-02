import { StyleSheet, Text, TextInput, View, type TextInputProps } from "react-native";
import { useTema } from "@/lib/tema";

type Props = TextInputProps & { etiqueta: string; ayuda?: string; error?: boolean };

export function Campo({ etiqueta, ayuda, error, style, ...props }: Props) {
  const t = useTema();
  return (
    <View style={estilos.campo}>
      <Text style={[estilos.etiqueta, { color: t.tinta }]}>{etiqueta}</Text>
      <TextInput
        accessibilityLabel={etiqueta}
        placeholderTextColor={t.tintaSuave}
        style={[
          estilos.entrada,
          { backgroundColor: t.campo, color: t.tinta, borderColor: error ? t.alerta : t.bordeCampo },
          style,
        ]}
        {...props}
      />
      {ayuda ? <Text style={[estilos.ayuda, { color: error ? t.alerta : t.tintaSuave }]}>{ayuda}</Text> : null}
    </View>
  );
}

export const estilos = StyleSheet.create({
  campo: { gap: 6 },
  etiqueta: { fontSize: 14, fontWeight: "600" },
  entrada: { minHeight: 48, borderWidth: 1, borderRadius: 10, paddingHorizontal: 14, fontSize: 16 },
  ayuda: { fontSize: 13 },
});
