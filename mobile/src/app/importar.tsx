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
import { useTema } from "@/lib/tema";
import type { InformeImportacion } from "@/lib/tipos";

const TAMANO_MAXIMO = 2_000_000; // el mismo tope que la API y la web

const COLUMNAS: [string, string][] = [
  ["instalacion", "Nombre de la instalación"],
  ["categoria", "Código (p. ej. S2_ELEC) o nombre"],
  ["fecha_inicio", "dd/mm/aaaa, dentro del año"],
  ["fecha_fin", "dd/mm/aaaa, igual o posterior al inicio"],
  ["cantidad", "Mayor que cero, con coma decimal (1500,5)"],
  ["unidad", "l, gal, m3, kwh, mwh, km, kg, t, usd…"],
  ["documento", "Opcional: n.º de factura (no se repite)"],
];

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
    throw new Error("Los .xls antiguos no se pueden leer. Guárdalo como .xlsx (Libro de Excel) o como CSV.");
  }
  const archivo = new File(asset.uri);
  if (/\.xlsx$/i.test(nombre)) return { nombre, formato: "xlsx", contenido: await archivo.base64() };
  if (/\.(csv|txt)$/i.test(nombre)) return { nombre, formato: "csv", contenido: await leerTexto(archivo) };
  throw new Error("Elige un archivo Excel (.xlsx) o CSV.");
}

export default function Importar() {
  const t = useTema();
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
      return setError("El archivo supera los 2 MB. Divídelo en varios archivos.");
    }
    setEstado("validando");
    try {
      const leido = await leer(asset);
      setArchivo(leido);
      setInforme(await api.validarImportacion(periodoId, leido));
    } catch (e) {
      setError(e instanceof Error ? e.message : "No se pudo leer el archivo.");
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
      Alert.alert("Importación lista",
        `${creados === 1 ? "Se importó 1 registro" : `Se importaron ${creados} registros`} en borrador. Calcula el período para sumarlos al total.`);
    } catch (e) {
      setError(e instanceof Error ? e.message : "No se pudo importar el archivo.");
      setEstado("inicio");
    }
  }

  const conErrores = informe !== null && informe.totalErrores > 0;
  const filasConError = informe ? new Set(informe.errores.map((e) => e.fila)).size : 0;
  const ocupado = estado !== "inicio";

  return (
    <ScrollView style={{ backgroundColor: t.fondo }}
      contentContainerStyle={[estilos.contenido, { paddingBottom: insets.bottom + 24 }]}>
      <Stack.Screen options={{ title: `Importar · ${params.anio}` }} />

      <Text style={[estilos.texto, { color: t.tintaSuave }]}>
        Los registros se agregan al período {params.anio} en borrador. Si alguna fila tiene un error no se importa
        ninguna: corrige el archivo y vuelve a cargarlo.
      </Text>

      <Text style={[estilos.seccion, { color: t.tinta }]}>1. Prepara el archivo</Text>
      <Text style={[estilos.texto, { color: t.tintaSuave }]}>
        Excel (.xlsx) o CSV, con una fila por registro y esta cabecera. La plantilla con listas desplegables se
        descarga desde la versión web.
      </Text>
      <View style={[estilos.tarjeta, { backgroundColor: t.superficie, borderColor: t.linea }]}>
        {COLUMNAS.map(([c, d]) => (
          <View key={c} style={estilos.columna}>
            <Text style={[estilos.codigo, { color: t.tinta }]}>{c}</Text>
            <Text style={{ color: t.tintaSuave, fontSize: 14, flexShrink: 1 }}>{d}</Text>
          </View>
        ))}
      </View>

      <Text style={[estilos.seccion, { color: t.tinta }]}>2. Carga y revisa</Text>
      <Boton texto={archivo ? "Elegir otro archivo" : "Elegir archivo"} variante="secundario" onPress={elegir}
        cargando={estado === "validando"} deshabilitado={ocupado} />
      {archivo && <Text style={{ color: t.tintaSuave, fontSize: 14 }} numberOfLines={1}>Archivo: {archivo.nombre}</Text>}
      {estado === "validando" && <Text style={{ color: t.tintaSuave }}>Revisando el archivo…</Text>}
      {error ? <Mensaje tipo="error" texto={error} /> : null}

      {informe && conErrores && (
        <>
          <Mensaje tipo="error" texto={
            `${filasConError === 1 ? "1 fila tiene" : `${filasConError} filas tienen`} errores (de ${informe.filas}). ` +
            "Corrige el archivo y vuelve a cargarlo: no se importa nada hasta que no haya errores."} />
          <View style={[estilos.tarjeta, { backgroundColor: t.superficie, borderColor: t.linea }]}>
            {informe.errores.map((e, i) => (
              <View key={i} style={[estilos.error, i > 0 && { borderTopColor: t.linea, borderTopWidth: StyleSheet.hairlineWidth }]}>
                <Text style={{ color: t.tinta, fontSize: 14, fontWeight: "600" }}>
                  Fila {e.fila}{e.columna ? ` · ${e.columna}` : ""}
                </Text>
                <Text style={{ color: t.tintaSuave, fontSize: 14 }}>{e.mensaje}</Text>
              </View>
            ))}
          </View>
          {informe.totalErrores > informe.errores.length && (
            <Text style={{ color: t.tintaSuave, fontSize: 14 }}>
              Se muestran los primeros {informe.errores.length} de {informe.totalErrores} errores.
            </Text>
          )}
        </>
      )}

      {informe && !conErrores && (
        <>
          <Mensaje tipo="ok" texto={`${informe.validas === 1 ? "1 registro listo" : `${informe.validas} registros listos`} para importar.`} />
          <View style={[estilos.tarjeta, { backgroundColor: t.superficie, borderColor: t.linea }]}>
            {informe.resumen.map((r) => (
              <View key={`${r.categoria}-${r.unidad}`} style={estilos.resumen}>
                <Text style={{ color: t.tinta, fontSize: 15, flexShrink: 1 }}>{r.categoria}</Text>
                <Text style={{ color: t.tintaSuave, fontSize: 14, fontVariant: ["tabular-nums"] }}>
                  {r.filas} {r.filas === 1 ? "fila" : "filas"} · {formatoCantidad(r.cantidad)} {r.unidad}
                </Text>
              </View>
            ))}
          </View>
        </>
      )}

      <Boton
        texto={informe && !conErrores ? `Importar ${informe.validas} ${informe.validas === 1 ? "registro" : "registros"}` : "Importar"}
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
