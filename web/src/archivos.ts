// Contenido de un archivo en base64 (sin el prefijo "data:…;base64,"), como lo esperan los endpoints de la API.
export function base64(bytes: ArrayBuffer): string {
  const arreglo = new Uint8Array(bytes);
  let binario = "";
  // Por tramos: String.fromCharCode con millones de argumentos desborda la pila.
  for (let i = 0; i < arreglo.length; i += 0x8000) {
    binario += String.fromCharCode(...arreglo.subarray(i, i + 0x8000));
  }
  return btoa(binario);
}

// Guarda en el equipo un archivo recibido de la API (exportaciones, plantillas, evidencias).
export function guardarArchivo(archivo: Blob, nombre: string) {
  const url = URL.createObjectURL(archivo);
  const enlace = document.createElement("a");
  enlace.href = url;
  enlace.download = nombre;
  enlace.click();
  setTimeout(() => URL.revokeObjectURL(url), 0);
}
