import { Redirect } from "expo-router";
import { useState } from "react";
import { KeyboardAvoidingView, Platform, ScrollView, StyleSheet, Text, View } from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { Boton } from "@/componentes/Boton";
import { Campo } from "@/componentes/Campo";
import { Mensaje } from "@/componentes/Mensaje";
import { URL_API } from "@/lib/api";
import { useSesion } from "@/lib/sesion";
import { useTema } from "@/lib/tema";

export default function Ingresar() {
  const t = useTema();
  const { usuario, ingresar } = useSesion();
  const [email, setEmail] = useState("");
  const [clave, setClave] = useState("");
  const [enviando, setEnviando] = useState(false);
  const [error, setError] = useState<string | null>(null);

  if (usuario) return <Redirect href="/" />;

  async function enviar() {
    setError(null);
    if (!email.trim() || !clave) {
      setError("Escribe tu correo y tu contraseña.");
      return;
    }
    setEnviando(true);
    try {
      await ingresar(email.trim(), clave);
    } catch (e) {
      setError(e instanceof Error ? e.message : "No se pudo ingresar.");
    } finally {
      setEnviando(false);
    }
  }

  return (
    <SafeAreaView style={{ flex: 1, backgroundColor: t.fondo }}>
      <KeyboardAvoidingView style={{ flex: 1 }} behavior={Platform.OS === "ios" ? "padding" : undefined}>
        <ScrollView contentContainerStyle={estilos.contenido} keyboardShouldPersistTaps="handled">
          <View style={estilos.marca}>
            <View style={[estilos.logo, { backgroundColor: t.alcance["1"] }]} />
            <Text style={[estilos.nombre, { color: t.tinta }]}>Huella Carbono</Text>
          </View>
          <Text style={[estilos.titulo, { color: t.tinta }]}>Ingresar</Text>
          <Text style={{ color: t.tintaSuave, fontSize: 15, lineHeight: 21 }}>
            Registra la actividad de tus instalaciones desde terreno. Usa la misma cuenta que en la web.
          </Text>

          <Campo etiqueta="Correo" value={email} onChangeText={setEmail} autoCapitalize="none" autoCorrect={false}
            keyboardType="email-address" textContentType="username" autoComplete="email" returnKeyType="next" />
          <Campo etiqueta="Contraseña" value={clave} onChangeText={setClave} secureTextEntry
            textContentType="password" autoComplete="password" returnKeyType="go" onSubmitEditing={enviar} />

          {error ? <Mensaje tipo="error" texto={error} /> : null}
          <Boton texto="Ingresar" onPress={enviar} cargando={enviando} />

          {__DEV__ ? <Text style={[estilos.servidor, { color: t.tintaSuave }]}>API: {URL_API}</Text> : null}
        </ScrollView>
      </KeyboardAvoidingView>
    </SafeAreaView>
  );
}

const estilos = StyleSheet.create({
  contenido: { padding: 24, gap: 18, flexGrow: 1, justifyContent: "center" },
  marca: { flexDirection: "row", alignItems: "center", gap: 10, marginBottom: 12 },
  logo: { width: 28, height: 28, borderRadius: 8 },
  nombre: { fontSize: 18, fontWeight: "700" },
  titulo: { fontSize: 30, fontWeight: "800" },
  servidor: { fontSize: 12, textAlign: "center", marginTop: 8 },
});
