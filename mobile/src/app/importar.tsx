import * as DocumentPicker from "expo-document-picker";
import { File } from "expo-file-system";
import { Stack, router, useLocalSearchParams } from "expo-router";
import { useState } from "react";
import { Alert, Platform, ScrollView, StyleSheet, Text, View } from "react-native";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import { Boton } from "@/componentes/Boton";
import { Mensaje } from "@/componentes/Mensaje";
import { api, type ArchivoImportacion } from "@/lib/api";
import { formatoCantidad } from "@/lib/formato";
import { textos, useTextos } from "@/lib/idioma";
import { useTema } from "@/lib/tema";
import type { InformeImportacion } from "@/lib/tipos";

const TAMANO_MAXIMO = 2_000_000; // el mismo tope que la API y la web

// Cabecera del archivo, en orden. Los nombres de columna no se traducen; su descripción sí (lib/i18n).
const COLUMNAS = ["instalacion", "categoria", "fecha_inicio", "fecha_fin", "cantidad", "unidad", "documento"] as const;

// Algunos gestores de archivos de Android entregan los CSV con tipos poco comunes: se acepta un abanico
// amplio y se decide por la extensión del nombre.
const TIPOS = [
  "text/csv", "text/comma-separated-values", "application/csv", "text/plain",
  "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "application/vnd.ms-excel",
  "application/octet-stream",
];

// CSV en UTF-8; si no lo es (Excel en Windows suele guardar en Windows-1252), se leen los bytes como Latin-1,
// que cubre las tildes y la ñ.
async function leerTexto(archivo: File): Promise<string> {
  const texto = await archivo.text();
  if (!texto.includes("�")) return texto;
  const bytes = await archivo.bytes();
  let latin1 = "";
  for (let i = 0; i < bytes.length; i += 0x8000) latin1 += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  return latin1;
}

async function leer(asset: DocumentPicker.DocumentPickerAsset): Promise<ArchivoImportacion> {
  const nombre = asset.name;
  if (/\.xls$/i.test(nombre)) {
    throw new Error(textos().importar.errores.xlsAntiguo);
  }
  const archivo = new File(asset.uri);
  if (/\.xlsx$/i.test(nombre)) return { nombre, formato: "xlsx", contenido: await archivo.base64() };
  if (/\.(csv|txt)$/i.test(nombre)) return { nombre, formato: "csv", contenido: await leerTexto(archivo) };
  throw new Error(textos().importar.errores.formato);
}

  export default function Importar() {
  const t = useTema();
  const tx = useTextos();
  const insets = useSafeAreaInsets();
  const params = useLocalSearchParams<{ periodoId: string; anio: string }>();
  const periodoId = Number(params.periodoId);
  const [archivo, setArchivo] = useState<ArchivoImportacion | null>(null);
  const [informe, setInforme] = useState<InformeImportacion | null>(null);
  const [estado, setEstado] = useState<"inicio" | "validando" | "importando">("inicio");
  const [error, setError] = useState<string | null>(null);

  async function elegir() {
    setError(null);
    const r = await DocumentPicker.getDocumentAsync({ type: TIPOS, copyToCacheDirectory: true });
    if (r.canceled || !r.assets[0]) return;
    const asset = r.assets[0];
    setArchivo(null);
    setInforme(null);
    if (asset.size !== undefined && asset.size > TAMANO_MAXIMO) {
      return setError(tx.importar.errores.tamano);
    }
    setEstado("validando");
    try {
      const leido = await leer(asset);
      setArchivo(leido);
      setInforme(await api.validarImportacion(periodoId, leido));
    } catch (e) {
      setError(e instanceof Error ? e.message : tx.importar.errores.leer);
    } finally {
      setEstado("inicio");
    }
  }

  async function importar() {
    if (!archivo) return;
    setEstado("importando");
    setError(null);
    try {
      const { creados } = await api.importar(periodoId, archivo);
      // El inventario se recarga solo al volver a mostrarse.
      router.back();
      Alert.alert(tx.importar.listoTitulo, tx.importar.listoMensaje(creados));
    } catch (e) {
      setError(e instanceof Error ? e.message : tx.importar.errores.importar);
      setEstado("inicio");
    }
  }

  const conErrores = informe !== null && informe.totalErrores > 0;
  const filasConError = informe ? new Set(informe.errores.map((e) => e.fila)).size : 0;
  const ocupado = estado !== "inicio";

  return (
    <ScrollView style={{ backgroundColor: t.fondo }}
      contentContainerStyle={[estilos.contenido, { paddingBottom: insets.bottom + 24 }]}>
      <Stack.Screen options={{ title: tx.importar.titulo(params.anio) }} />

      <Text style={[estilos.texto, { color: t.tintaSuave }]}>
        {tx.importar.intro(params.anio)}
      </Text>

      <Text style={[estilos.seccion, { color: t.tinta }]}>{tx.importar.paso1}</Text>
      <Text style={[estilos.texto, { color: t.tintaSuave }]}>
        {tx.importar.paso1Texto}
      </Text>
      <View style={[estilos.tarjeta, { backgroundColor: t.superficie, borderColor: t.linea }]}>
        {COLUMNAS.map((c) => (
          <View key={c} style={estilos.columna}>
            <Text style={[estilos.codigo, { color: t.tinta }]}>{c}</Text>
            <Text style={{ color: t.tintaSuave, fontSize: 14, flexShrink: 1 }}>{tx.importar.columnas[c]}</Text>
          </View>
        ))}
      </View>

      <Text style={[estilos.seccion, { color: t.tinta }]}>{tx.importar.paso2}</Text>
      <Boton texto={archivo ? tx.importar.elegirOtro : tx.importar.elegir} variante="secundario" onPress={elegir}
        cargando={estado === "validando"} deshabilitado={ocupado} />
      {archivo && <Text style={{ color: t.tintaSuave, fontSize: 14 }} numberOfLines={1}>{tx.importar.archivo(archivo.nombre)}</Text>}
      {estado === "validando" && <Text style={{ color: t.tintaSuave }}>{tx.importar.revisando}</Text>}
      {error ? <Mensaje tipo="error" texto={error} /> : null}

      {informe && conErrores && (
        <>
          <Mensaje tipo="error" texto={tx.importar.filasConError(filasConError, informe.filas)} />
          <View style={[estilos.tarjeta, { backgroundColor: t.superficie, borderColor: t.linea }]}>
            {informe.errores.map((e, i) => (
              <View key={i} style={[estilos.error, i > 0 && { borderTopColor: t.linea, borderTopWidth: StyleSheet.hairlineWidth }]}>
                <Text style={{ color: t.tinta, fontSize: 14, fontWeight: "600" }}>
                  {tx.importar.fila(e.fila, e.columna)}
                </Text>
                <Text style={{ color: t.tintaSuave, fontSize: 14 }}>{e.mensaje}</Text>
              </View>
            ))}
          </View>
          {informe.totalErrores > informe.errores.length && (
            <Text style={{ color: t.tintaSuave, fontSize: 14 }}>
              {tx.importar.primeros(informe.errores.length, informe.totalErrores)}
            </Text>
          )}
        </>
      )}

      {informe && !conErrores && (
        <>
          <Mensaje tipo="ok" texto={tx.importar.listos(informe.validas)} />
          <View style={[estilos.tarjeta, { backgroundColor: t.superficie, borderColor: t.linea }]}>
            {informe.resumen.map((r) => (
              <View key={`${r.categoria}-${r.unidad}`} style={estilos.resumen}>
                <Text style={{ color: t.tinta, fontSize: 15, flexShrink: 1 }}>{r.categoria}</Text>
                <Text style={{ color: t.tintaSuave, fontSize: 14, fontVariant: ["tabular-nums"] }}>
                  {tx.importar.filas(r.filas)} · {formatoCantidad(r.cantidad)} {r.unidad}
                </Text>
              </View>
            ))}
          </View>
        </>
      )}

      <Boton
        texto={tx.importar.boton(informe && !conErrores ? informe.validas : null)}
        onPress={importar} cargando={estado === "importando"}
        deshabilitado={!informe || conErrores || informe.validas === 0 || ocupado} estilo={{ marginTop: 8 }} />
    </ScrollView>
  );
}

const estilos = StyleSheet.create({
  contenido: { padding: 20, gap: 12 },
  texto: { fontSize: 15, lineHeight: 21 },
  seccion: { fontSize: 17, fontWeight: "700", marginTop: 8 },
  tarjeta: { borderWidth: 1, borderRadius: 14, padding: 14, gap: 10 },
  columna: { gap: 2 },
  codigo: { fontFamily: Platform.select({ ios: "Menlo", default: "monospace" }), fontSize: 13, fontWeight: "600" },
  error: { gap: 2, paddingTop: 8 },
  resumen: { flexDirection: "row", justifyContent: "space-between", gap: 12 },
});
