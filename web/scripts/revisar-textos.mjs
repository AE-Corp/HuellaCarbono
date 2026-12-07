// Revisa que cada texto de la interfaz tenga traducción en todos los idiomas.
//   npm run revisar-textos          → lista lo que falta o sobra en en.ts y ko.ts (sale con error si falta algo)
//   npm run revisar-textos -- --json → imprime todas las claves encontradas en el código
// Un comentario «revisar-textos: ignorar» en la línea anterior acepta un argumento no literal (p. ej. un ayudante
// que recibe las claves de quien lo llama).
//
// Las claves son los textos en español que reciben t(), tj() (primer argumento) y tn() (segundo y tercero).
// Deben ser literales: un texto armado en tiempo de ejecución no se puede traducir.
import { readdirSync, readFileSync, statSync } from "node:fs";
import { join, relative } from "node:path";
import { fileURLToPath } from "node:url";

const raiz = fileURLToPath(new URL("../src", import.meta.url));

function archivos(dir) {
  return readdirSync(dir).flatMap((n) => {
    const ruta = join(dir, n);
    if (statSync(ruta).isDirectory()) return n === "i18n" ? [] : archivos(ruta);
    return /\.(ts|tsx)$/.test(n) ? [ruta] : [];
  });
}

// Lee un literal "…", '…' o `…` desde la posición i (que apunta a la comilla). Devuelve [valor, fin].
function leerLiteral(s, i) {
  const q = s[i];
  let j = i + 1;
  let valor = "";
  while (j < s.length && s[j] !== q) {
    if (s[j] === "\\") {
      const c = s[j + 1];
      valor += c === "n" ? "\n" : c === "t" ? "\t" : c;
      j += 2;
      continue;
    }
    if (q === "`" && s[j] === "$" && s[j + 1] === "{") return [null, saltarHasta(s, j + 2, "}")];
    valor += s[j++];
  }
  return [valor, j + 1];
}

// Avanza hasta el cierre que corresponde (respetando strings y anidamiento). Devuelve la posición siguiente.
function saltarHasta(s, i, cierre) {
  const pila = [cierre];
  while (i < s.length && pila.length) {
    const c = s[i];
    if (c === '"' || c === "'" || c === "`") { i = leerLiteral(s, i)[1]; continue; }
    if (c === "(" ) pila.push(")");
    else if (c === "{") pila.push("}");
    else if (c === "[") pila.push("]");
    else if (c === pila[pila.length - 1]) pila.pop();
    i++;
  }
  return i;
}

// Separa los argumentos de una llamada que empieza en i (después de "("). Devuelve los textos de cada argumento.
function argumentos(s, i) {
  const args = [];
  let inicio = i;
  let profundidad = 0;
  while (i < s.length) {
    const c = s[i];
    if (c === '"' || c === "'" || c === "`") { i = leerLiteral(s, i)[1]; continue; }
    if (c === "(" || c === "{" || c === "[") profundidad++;
    else if (c === ")" || c === "}" || c === "]") {
      if (profundidad === 0) { args.push(s.slice(inicio, i)); break; }
      profundidad--;
    } else if (c === "," && profundidad === 0) { args.push(s.slice(inicio, i)); inicio = i + 1; }
    i++;
  }
  return args;
}

// Literales de nivel superior de un argumento (incluye las dos ramas de un ternario).
function literales(arg) {
  const out = [];
  let dinamico = false;
  for (let i = 0; i < arg.length; i++) {
    const c = arg[i];
    if (c === '"' || c === "'" || c === "`") {
      const [v, fin] = leerLiteral(arg, i);
      if (v === null) dinamico = true; else out.push(v);
      i = fin - 1;
    } else if (c === "(" || c === "{" || c === "[") {
      i = saltarHasta(arg, i + 1, c === "(" ? ")" : c === "{" ? "}" : "]") - 1;
    }
  }
  return { out, dinamico: dinamico || out.length === 0 };
}

const claves = new Map(); // clave → primer lugar donde aparece
const avisos = [];
for (const ruta of archivos(raiz)) {
  const s = readFileSync(ruta, "utf8");
  const re = /(?<![\w.$])(t|tn|tj|plural)\(/g;
  let m;
  while ((m = re.exec(s))) {
    const args = argumentos(s, m.index + m[0].length);
    const indices = m[1] === "tn" || m[1] === "plural" ? [1, 2] : [0];
    const linea = s.slice(0, m.index).split("\n").length;
    const lugar = `${relative(raiz, ruta)}:${linea}`;
    for (const k of indices) {
      if (args[k] === undefined) continue;
      const { out, dinamico } = literales(args[k]);
      const anterior = s.slice(0, m.index).split("\n").slice(-2).join("\n");
      if (dinamico && !anterior.includes("revisar-textos: ignorar")) avisos.push(`${lugar}: ${m[1]}() con un texto que no es literal`);
      for (const v of out) if (!claves.has(v)) claves.set(v, lugar);
    }
  }
}

if (process.argv.includes("--json")) {
  console.log(JSON.stringify([...claves.keys()], null, 2));
  process.exit(0);
}

let faltan = 0;
for (const idioma of ["en", "ko"]) {
  const fuente = readFileSync(join(raiz, "i18n", `${idioma}.ts`), "utf8");
  const definidas = new Set();
  for (const m of fuente.matchAll(/^\s*("(?:[^"\\]|\\.)*")\s*:/gm)) definidas.add(JSON.parse(m[1]));
  const sinTraducir = [...claves.keys()].filter((k) => !definidas.has(k));
  const sobran = [...definidas].filter((k) => !claves.has(k));
  faltan += sinTraducir.length;
  console.log(`${idioma}: ${claves.size - sinTraducir.length} de ${claves.size} textos traducidos`);
  for (const k of sinTraducir) console.log(`  falta  ${JSON.stringify(k)}  (${claves.get(k)})`);
  for (const k of sobran) console.log(`  sobra  ${JSON.stringify(k)}`);
}
for (const a of avisos) console.log(`aviso: ${a}`);
process.exit(faltan > 0 ? 1 : 0);
