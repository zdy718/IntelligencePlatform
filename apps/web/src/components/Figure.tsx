// Original sample evidence, drawn as SVG until real photographs exist.
import type { DomainObject } from "@/core/types";

const SOCK_PATH = "M30 6 h26 v46 q0 8 8 12 l22 11 q11 6 5 16 q-4 6 -15 4 l-41 -9 q-15 -4 -13 -19 z";

export function SockGlyph({
  color = "#1d1f22", stripes = false, repair = false, size = 64, dashed = false, label,
}: { color?: string; stripes?: boolean; repair?: boolean; size?: number; dashed?: boolean; label?: string }) {
  const id = `clip-${color.replace("#", "")}-${stripes ? 1 : 0}-${repair ? 1 : 0}`;
  return (
    <svg viewBox="0 0 100 100" width={size} height={size} role="img" aria-label={label ?? "Sock"}>
      <defs>
        <clipPath id={id}><path d={SOCK_PATH} /></clipPath>
      </defs>
      {dashed ? (
        <path d={SOCK_PATH} fill="none" stroke="#f2be65" strokeDasharray="4 4" strokeWidth={2} />
      ) : (
        <>
          <path d={SOCK_PATH} fill={color} stroke="#4a5560" strokeWidth={1.5} />
          <rect x={28} y={6} width={30} height={8} fill="rgba(255,255,255,0.08)" clipPath={`url(#${id})`} />
          {stripes && [18, 27, 36].map((y) => <rect key={y} x={28} y={y} width={32} height={3} fill="#e9ede9" clipPath={`url(#${id})`} />)}
          {repair && (
            <g stroke="#f2be65" strokeWidth={1.6} clipPath={`url(#${id})`}>
              {Array.from({ length: 7 }, (_, i) => <line key={i} x1={24 + i * 2.4} y1={62} x2={27 + i * 2.4} y2={74} />)}
            </g>
          )}
        </>
      )}
    </svg>
  );
}

export function SockPortrait({ obj, size = 72 }: { obj?: DomainObject; size?: number }) {
  if (!obj) return null;
  return <SockGlyph color={obj.color} stripes={obj.pattern === "stripes"} repair={obj.repair} size={size} label={`${obj.id}, ${obj.label}`} />;
}

function HeelCrop({ caption, recovered = false, plain = false }: { caption: string; recovered?: boolean; plain?: boolean }) {
  return (
    <svg viewBox="0 0 160 120" width="100%" role="img" aria-label={caption} style={{ maxWidth: 220, display: "block" }}>
      <rect width={160} height={120} fill={recovered ? "#cfc7b4" : "#e7e5dc"} />
      {recovered && <path d="M0 95 Q40 80 80 98 T160 90 V120 H0 Z" fill="#e8e1cf" />}
      <defs>
        <clipPath id={`heel-${caption.slice(0, 3)}`}><path d="M20 10 h70 v40 q0 20 20 30 l40 10 v30 H20 Z" /></clipPath>
      </defs>
      <g transform={recovered ? "rotate(-8 80 60)" : undefined}>
        <path d="M20 10 h70 v40 q0 20 20 30 l40 10 v30 H20 Z" fill="#1d1f22" />
        <g clipPath={`url(#heel-${caption.slice(0, 3)})`}>
          {Array.from({ length: 12 }, (_, r) => (
            <line key={r} x1={20} x2={150} y1={14 + r * 9} y2={14 + r * 9} stroke="#2b2e32" strokeWidth={1} />
          ))}
        </g>
        {!plain && (
          <g stroke="#f2be65" strokeWidth={2.2} strokeLinecap="round">
            {Array.from({ length: 14 }, (_, i) => <line key={i} x1={44 + i * 4.2} y1={70} x2={48 + i * 4.2} y2={92} />)}
          </g>
        )}
      </g>
      {recovered && <circle cx={128} cy={30} r={3} fill="#8d949a" opacity={0.6} />}
      <text x={6} y={114} fontFamily="monospace" fontSize={9} fill="#333">{caption}</text>
    </svg>
  );
}

export function Figure({ kind, objects = [] }: { kind?: string; objects?: DomainObject[] }) {
  const sock = (id: string) => objects.find((o) => o.id === id);
  switch (kind) {
    case "heel-intake":
      return <HeelCrop caption="R42 · INTAKE · HEEL" />;
    case "heel-recovered":
      return <HeelCrop caption="E07 · RECOVERED IN D03" recovered />;
    case "heel-compare":
      return (
        <div style={{ display: "flex", gap: 8 }}>
          <HeelCrop caption="R42 · INTAKE" />
          <HeelCrop caption="E07 · RECOVERED" recovered />
        </div>
      );
    case "plain-recovered":
      return <HeelCrop caption="E15 · RECOVERED · NO FEATURES" recovered plain />;
    case "plain-compare":
      return (
        <div style={{ display: "flex", gap: 8 }}>
          <HeelCrop caption="G09 · REFERENCE" plain />
          <HeelCrop caption="E15 · RECOVERED" recovered plain />
        </div>
      );
    case "manifest":
      return (
        <svg viewBox="0 0 160 90" width="100%" style={{ maxWidth: 260 }} role="img" aria-label="Handwritten packing list">
          <rect x={30} y={4} width={100} height={84} fill="#ece6d3" transform="rotate(-2 80 45)" />
          {Array.from({ length: 7 }, (_, i) => (
            <path key={i} d={`M42 ${16 + i * 10} q 18 -3 ${40 + (i % 3) * 10} 0`} stroke="#3a4a6a" strokeWidth={1.4} fill="none" transform="rotate(-2 80 45)" />
          ))}
        </svg>
      );
    case "washer-count":
      return (
        <svg viewBox="0 0 200 90" width="100%" style={{ maxWidth: 300 }} role="img" aria-label="Six socks counted at the washer door">
          <rect x={4} y={6} width={66} height={80} rx={4} fill="#d9dde0" />
          <circle cx={37} cy={50} r={24} fill="#4c5964" stroke="#9aa6ae" strokeWidth={4} />
          {Array.from({ length: 6 }, (_, i) => (
            <g key={i} transform={`translate(${80 + (i % 3) * 38} ${i < 3 ? 4 : 46}) scale(0.38)`}>
              <path d={SOCK_PATH} fill="#3a4450" stroke="#8abdeb" strokeWidth={3} />
            </g>
          ))}
        </svg>
      );
    case "basket-transfer":
      return (
        <svg viewBox="0 0 200 90" width="100%" style={{ maxWidth: 300 }} role="img" aria-label="Basket carrying an uncounted load">
          <path d="M40 30 h120 l-12 55 h-96 z" fill="#2f6aa3" />
          {Array.from({ length: 6 }, (_, i) => <line key={i} x1={52 + i * 18} y1={36} x2={58 + i * 15} y2={80} stroke="#4e88c2" strokeWidth={3} />)}
          <ellipse cx={100} cy={30} rx={58} ry={14} fill="#d8d4c8" />
          <text x={100} y={22} textAnchor="middle" fontFamily="monospace" fontSize={16} fill="#f2be65">? ? ?</text>
        </svg>
      );
    case "unloading-photo":
      return (
        <svg viewBox="0 0 200 120" width="100%" style={{ maxWidth: 300 }} role="img" aria-label="Partial photograph of the dryer opening: rolled cover, four socks visible">
          <rect width={200} height={120} fill="#22282e" />
          <circle cx={100} cy={64} r={52} fill="#14181c" stroke="#8d949a" strokeWidth={6} />
          <circle cx={98} cy={66} r={30} fill="#dcd6c8" />
          <path d="M74 56 q24 -16 48 0 M76 72 q22 14 44 0 M86 48 q12 20 0 36" stroke="#bfb7a5" strokeWidth={3} fill="none" />
          {[[52, 40, "#8d949a"], [140, 52, "#2c3e66"], [60, 92, "#8d949a"], [132, 96, "#1d1f22"]].map(([x, y, c], i) => (
            <g key={i} transform={`translate(${x} ${y}) scale(0.22) rotate(${i * 40})`}><path d={SOCK_PATH} fill={c as string} stroke="#666" strokeWidth={3} /></g>
          ))}
          <g stroke="#e9ede9" strokeWidth={2} fill="none">
            <path d="M8 22 v-14 h14 M178 8 h14 v14 M8 98 v14 h14 M192 98 v14 h-14" />
          </g>
          <text x={8} y={116} fontFamily="monospace" fontSize={8} fill="#e9ede9">E04 · 22:28 · PARTIAL VIEW</text>
        </svg>
      );
    case "folding-count":
    case "folding-count-blackout": {
      const blackout = kind === "folding-count-blackout";
      const items: { color: string; stripes?: boolean; dashed?: boolean }[] = blackout
        ? [...Array(5).fill({ color: "#1d1f22" }), { color: "#b0413e" }, { color: "", dashed: true }]
        : [
            { color: sock("S011")?.color ?? "#8d949a" }, { color: sock("S012")?.color ?? "#8d949a" },
            { color: "#2c3e66", stripes: true }, { color: "#2c3e66", stripes: true }, { color: "#1d1f22" }, { color: "", dashed: true },
          ];
      return (
        <div style={{ display: "flex", gap: 2, flexWrap: "wrap", background: "#2a3138", padding: 6, borderRadius: 4 }} role="img" aria-label={blackout ? "Five black socks, one red sock, one empty place" : "Five socks counted, one place empty"}>
          {items.map((it, i) => <SockGlyph key={i} color={it.color} stripes={it.stripes} dashed={it.dashed} size={38} label={it.dashed ? "Absent" : "Sock"} />)}
        </div>
      );
    }
    case "bed-placement":
      return (
        <svg viewBox="0 0 200 90" width="100%" style={{ maxWidth: 300 }} role="img" aria-label="Rolled duvet cover on the bed">
          <rect x={20} y={10} width={160} height={74} rx={6} fill="#3a4a5a" />
          <rect x={26} y={14} width={40} height={20} rx={4} fill="#c9cfd4" />
          <ellipse cx={120} cy={50} rx={36} ry={20} fill="#dcd6c8" />
          <path d="M92 44 q28 -12 56 2 M96 58 q24 10 48 -2" stroke="#bfb7a5" strokeWidth={3} fill="none" />
        </svg>
      );
    default:
      return null;
  }
}
