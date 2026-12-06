import { File, Paths } from "expo-file-system";
import * as Sharing from "expo-sharing";
import { Platform } from "react-native";
import { api, type FormatoInforme } from "./api";
import { textos } from "./idioma";

const TIPOS: Record<FormatoInforme, { mime: string; uti: string }> = {
  pdf: { mime: "application/pdf", uti: "com.adobe.pdf" },
  xlsx: { mime: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", uti: "org.openxmlformats.spreadsheetml.sheet" },
};

// Sin carpetas ni caracteres que el sistema de archivos no acepta.
const nombreSeguro = (nombre: string, formato: FormatoInforme) => {
  const limpio = nombre.replace(/[/\\:*?"<>|\u0000-\u001f]/g, "-").trim() || `inventario-emisiones.${formato}`;
  return limpio.toLowerCase().endsWith(`.${formato}`) ? limpio : `${limpio}.${formato}`;
};

// Descarga el informe del período y lo entrega al teléfono: la hoja de compartir del sistema permite abrirlo,
// guardarlo en Archivos o Drive, o enviarlo por correo o WhatsApp. En la versión web se descarga como siempre.
export async function descargarInforme(periodo: number, formato: FormatoInforme): Promise<void> {
  const { bytes, nombre } = await api.informe(periodo, formato);
  const archivo = nombreSeguro(nombre, formato);
  const tipo = TIPOS[formato];

  if (Platform.OS === "web") {
    const url = URL.createObjectURL(new Blob([bytes as BlobPart], { type: tipo.mime }));
    const enlace = document.createElement("a");
    enlace.href = url;
    enlace.download = archivo;
    enlace.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
    return;
  }

  if (!(await Sharing.isAvailableAsync())) throw new Error(textos().informe.sinCompartir);
  // En la caché: el sistema la limpia cuando necesita espacio. Se reemplaza si ya existía.
  const destino = new File(Paths.cache, archivo);
  destino.create({ overwrite: true });
  await destino.write(bytes);
  await Sharing.shareAsync(destino.uri, { mimeType: tipo.mime, UTI: tipo.uti, dialogTitle: archivo });
}
