import { Redirect } from "expo-router";
import { useState } from "react";
import { KeyboardAvoidingView, Platform, ScrollView, StyleSheet, Text, View } from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { Boton } from "@/componentes/Boton";
import { Campo } from "@/componentes/Campo";
import { Marca } from "@/componentes/Marca";
import { Mensaje } from "@/componentes/Mensaje";
import { URL_API } from "@/lib/api";
import { useTextos } from "@/lib/idioma";
import { useSesion } from "@/lib/sesion";
import { useTema } from "@/lib/tema";

export default function Ingresar() {
  const t = useTema();
  const tx = useTextos();
  const { usuario, ingresar } = useSesion();
  const [email, setEmail] = useState("");
  const [clave, setClave] = useState("");
  const [enviando, setEnviando] = useState(false);
  const [error, setError] = useState<string | null>(null);

  if (usuario) return <Redirect href="/" />;

  async function enviar() {
    setError(null);
    if (!email.trim() || !clave) {
      setError(tx.ingresar.faltanDatos);
      return;
    }
    setEnviando(true);
    try {
      await ingresar(email.trim(), clave);
    } catch (e) {
      setError(e instanceof Error ? e.message : tx.ingresar.error);
    } finally {
      setEnviando(false);
    }
  }

  return (
    <SafeAreaView style={{ flex: 1, backgroundColor: t.fondo }}>
      <KeyboardAvoidingView style={{ flex: 1 }} behavior={Platform.OS === "ios" ? "padding" : undefined}>
        <ScrollView contentContainerStyle={estilos.contenido} keyboardShouldPersistTaps="handled">
          <View style={estilos.marca}>
            <Marca t={t} />
          </View>
          <Text style={[estilos.titulo, { color: t.tinta }]}>{tx.ingresar.titulo}</Text>
          <Text style={{ color: t.tintaSuave, fontSize: 15, lineHeight: 21 }}>
            {tx.ingresar.intro}
          </Text>

          <Campo etiqueta={tx.ingresar.correo} value={email} onChangeText={setEmail} autoCapitalize="none" autoCorrect={false}
            keyboardType="email-address" textContentType="username" autoComplete="email" returnKeyType="next" />
          <Campo etiqueta={tx.ingresar.clave} value={clave} onChangeText={setClave} secureTextEntry
            textContentType="password" autoComplete="password" returnKeyType="go" onSubmitEditing={enviar} />

          {error ? <Mensaje tipo="error" texto={error} /> : null}
          <Boton texto={tx.ingresar.boton} onPress={enviar} cargando={enviando} />

          {__DEV__ ? <Text style={[estilos.servidor, { color: t.tintaSuave }]}>API: {URL_API}</Text> : null}
        </ScrollView>
      </KeyboardAvoidingView>
    </SafeAreaView>
  );
}

const estilos = StyleSheet.create({
  contenido: { padding: 24, gap: 18, flexGrow: 1, justifyContent: "center" },
  marca: { marginBottom: 12 },
  titulo: { fontSize: 30, fontWeight: "800" },
  servidor: { fontSize: 12, textAlign: "center", marginTop: 8 },
});
