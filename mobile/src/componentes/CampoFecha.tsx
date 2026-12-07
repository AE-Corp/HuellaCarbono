import { useState } from "react";
import { Modal, Pressable, StyleSheet, Text, View } from "react-native";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import { fechaVisible, isoDesdeFecha } from "@/lib/formato";
import { useTextos } from "@/lib/idioma";
import { useTema } from "@/lib/tema";
import { estilos as estilosCampo } from "./Campo";

type Props = {
  etiqueta: string;
  /** dd/mm/aaaa (vacío si no hay fecha). */
  valor: string;
  onCambio: (valor: string) => void;
  /** Límites en AAAA-MM-DD, inclusive. */
  minimo?: string;
  maximo?: string;
  deshabilitado?: boolean;
  error?: boolean;
};

const dos = (n: number) => String(n).padStart(2, "0");
const iso = (a: number, m: number, d: number) => `${a}-${dos(m + 1)}-${dos(d)}`;

// Campo de fecha que abre un calendario en una hoja (sin dependencias nativas: funciona en Expo Go).
export function CampoFecha({ etiqueta, valor, onCambio, minimo, maximo, deshabilitado, error }: Props) {
  const t = useTema();
  const tx = useTextos();
  const insets = useSafeAreaInsets();
  const elegida = isoDesdeFecha(valor);
  const [abierto, setAbierto] = useState(false);
  const [vista, setVista] = useState({ anio: 0, mes: 0 });

  function abrir() {
    // Se abre en el mes de la fecha elegida, o en el del mínimo, o en el actual.
    const base = elegida ?? minimo ?? iso(new Date().getFullYear(), new Date().getMonth(), new Date().getDate());
    const [a, m] = base.split("-").map(Number);
    setVista({ anio: a, mes: m - 1 });
    setAbierto(true);
  }

  function mover(delta: number) {
    setVista(({ anio, mes }) => {
      const total = anio * 12 + mes + delta;
      return { anio: Math.floor(total / 12), mes: total % 12 };
    });
  }

  const { anio, mes } = vista;
  const primerDia = new Date(anio, mes, 1);
  const diasDelMes = new Date(anio, mes + 1, 0).getDate();
  const desfase = (primerDia.getDay() + 6) % 7; // semana empieza el lunes
  const celdas: (number | null)[] = [
    ...Array<null>(desfase).fill(null),
    ...Array.from({ length: diasDelMes }, (_, i) => i + 1),
  ];
  while (celdas.length % 7) celdas.push(null);

  const finMes = iso(anio, mes, diasDelMes);
  const inicioMes = iso(anio, mes, 1);
  const puedeAtras = !minimo || inicioMes > minimo;
  const puedeAdelante = !maximo || finMes < maximo;

  return (
    <View style={estilosCampo.campo}>
      <Text style={[estilosCampo.etiqueta, { color: t.tinta }]}>{etiqueta}</Text>
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={`${etiqueta}: ${valor || tx.comun.sinElegir}`}
        disabled={deshabilitado}
        onPress={abrir}
        style={[estilosCampo.entrada, estilos.disparador,
          { backgroundColor: t.campo, borderColor: error ? t.alerta : t.bordeCampo, opacity: deshabilitado ? 0.6 : 1 }]}
      >
        <Text style={[estilos.valor, { color: valor ? t.tinta : t.tintaSuave }]} numberOfLines={1}>
          {valor || tx.comun.formatoFecha}
        </Text>
      </Pressable>

      <Modal visible={abierto} animationType="slide" transparent onRequestClose={() => setAbierto(false)}>
        <Pressable style={estilos.velo} onPress={() => setAbierto(false)} accessibilityLabel={tx.comun.cerrar} />
        <View style={[estilos.hoja, { backgroundColor: t.superficie, paddingBottom: insets.bottom + 16 }]}>
          <Text style={[estilos.titulo, { color: t.tintaSuave }]}>{etiqueta}</Text>

          <View style={estilos.cabecera}>
            <Pressable onPress={() => mover(-1)} disabled={!puedeAtras} hitSlop={8}
              accessibilityRole="button" accessibilityLabel={tx.comun.mesAnterior}
              style={[estilos.flecha, { opacity: puedeAtras ? 1 : 0.3 }]}>
              <Text style={[estilos.flechaTexto, { color: t.tinta }]}>‹</Text>
            </Pressable>
            <Text style={[estilos.mes, { color: t.tinta }]} accessibilityRole="header">
              {tx.comun.tituloMes(tx.comun.meses[mes], anio)}
            </Text>
            <Pressable onPress={() => mover(1)} disabled={!puedeAdelante} hitSlop={8}
              accessibilityRole="button" accessibilityLabel={tx.comun.mesSiguiente}
              style={[estilos.flecha, { opacity: puedeAdelante ? 1 : 0.3 }]}>
              <Text style={[estilos.flechaTexto, { color: t.tinta }]}>›</Text>
            </Pressable>
          </View>

          <View style={estilos.fila}>
            {tx.comun.diasSemana.map((d, i) => (
              <Text key={i} style={[estilos.diaSemana, { color: t.tintaSuave }]}>{d}</Text>
            ))}
          </View>

          <View style={estilos.grilla}>
            {celdas.map((dia, i) => {
              if (dia === null) return <View key={i} style={estilos.celda} />;
              const fecha = iso(anio, mes, dia);
              const fuera = (minimo && fecha < minimo) || (maximo && fecha > maximo);
              const activa = fecha === elegida;
              return (
                <Pressable key={i} disabled={!!fuera}
                  onPress={() => { onCambio(fechaVisible(fecha)); setAbierto(false); }}
                  accessibilityRole="button"
                  accessibilityLabel={fechaVisible(fecha)}
                  accessibilityState={{ selected: activa, disabled: !!fuera }}
                  style={estilos.celda}>
                  {({ pressed }) => (
                    <View style={[estilos.dia,
                      activa && { backgroundColor: t.accion },
                      !activa && pressed && { backgroundColor: t.fondo }]}>
                      <Text style={{
                        fontSize: 16,
                        fontWeight: activa ? "700" : "400",
                        color: activa ? t.accionTexto : t.tinta,
                        opacity: fuera ? 0.3 : 1,
                      }}>{dia}</Text>
                    </View>
                  )}
                </Pressable>
              );
            })}
          </View>
        </View>
      </Modal>
    </View>
  );
}

const estilos = StyleSheet.create({
  disparador: { flexDirection: "row", alignItems: "center" },
  valor: { flex: 1, fontSize: 16 },
  velo: { flex: 1, backgroundColor: "rgba(11,20,17,0.45)" },
  hoja: { borderTopLeftRadius: 16, borderTopRightRadius: 16, paddingTop: 16, paddingHorizontal: 16 },
  titulo: { fontSize: 14, fontWeight: "600", paddingHorizontal: 4, paddingBottom: 4 },
  cabecera: { flexDirection: "row", alignItems: "center", justifyContent: "space-between", paddingVertical: 8 },
  flecha: { width: 44, height: 44, alignItems: "center", justifyContent: "center" },
  flechaTexto: { fontSize: 28, lineHeight: 30 },
  mes: { fontSize: 17, fontWeight: "700" },
  fila: { flexDirection: "row" },
  diaSemana: { width: `${100 / 7}%`, textAlign: "center", fontSize: 13, fontWeight: "600", paddingVertical: 6 },
  grilla: { flexDirection: "row", flexWrap: "wrap" },
  celda: { width: `${100 / 7}%`, aspectRatio: 1, alignItems: "center", justifyContent: "center" },
  dia: { width: 40, height: 40, borderRadius: 20, alignItems: "center", justifyContent: "center" },
});
