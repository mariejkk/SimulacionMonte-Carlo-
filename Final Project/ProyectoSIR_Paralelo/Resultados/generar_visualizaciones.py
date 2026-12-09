import os
import numpy as np
import pandas as pd
import matplotlib.pyplot as plt
from PIL import Image, ImageDraw, ImageFont

try:
    font_header = ImageFont.truetype("arial.ttf", 16)
    font_sub = ImageFont.truetype("arialbd.ttf", 15)
except IOError:
    font_header = ImageFont.load_default()
    font_sub = ImageFont.load_default()

df_scaling = pd.read_csv("strong_scaling.csv")
col_speedup = "Speedup_vs_Seq" if "Speedup_vs_Seq" in df_scaling.columns else "Speedup"
col_efic = "Eficiencia_vs_Seq" if "Eficiencia_vs_Seq" in df_scaling.columns else "Eficiencia"

fig, (ax1, ax2) = plt.subplots(1, 2, figsize=(12, 5))

ax1.plot(df_scaling["Hilos"], df_scaling[col_speedup], "o-", linewidth=2.5, markersize=8, color="#1f77b4", label="Speed-up vs. Secuencial Real")
if "Speedup_vs_1Hilo" in df_scaling.columns:
    ax1.plot(df_scaling["Hilos"], df_scaling["Speedup_vs_1Hilo"], "s--", linewidth=1.8, markersize=6, color="#ff7f0e", label="Speed-up vs. Paralelo (1 Hilo)")
ax1.plot(df_scaling["Hilos"], df_scaling["Hilos"], ":", color="gray", label="Speed-up Ideal (Lineal)")
ax1.set_title("Strong Scaling: Speed-up vs. Número de Hilos", fontsize=12, fontweight="bold")
ax1.set_xlabel("Número de Hilos")
ax1.set_ylabel("Speed-up ($T_{seq} / T_p$)")
ax1.set_xticks(df_scaling["Hilos"])
ax1.grid(True, linestyle=":", alpha=0.7)
ax1.legend()

for x, y in zip(df_scaling["Hilos"], df_scaling[col_speedup]):
    ax1.annotate(f"{y:.2f}x", (x, y), textcoords="offset points", xytext=(0, 8), ha="center", fontweight="bold")

ax2.bar(df_scaling["Hilos"].astype(str), df_scaling[col_efic] * 100, color="#2ca02c", alpha=0.85, width=0.5)
ax2.axhline(100, color="gray", linestyle="--", label="Eficiencia Ideal (100%)")
ax2.set_title("Eficiencia Paralela (%)", fontsize=12, fontweight="bold")
ax2.set_xlabel("Número de Hilos")
ax2.set_ylabel("Eficiencia ($S_p / p \\times 100\\%$)")
ax2.set_ylim(0, 115)
ax2.grid(True, axis="y", linestyle=":", alpha=0.7)

for i, v in enumerate(df_scaling[col_efic] * 100):
    ax2.text(i, v + 2, f"{v:.1f}%", ha="center", fontweight="bold")

plt.tight_layout()
plt.savefig("grafica_speedup.png", dpi=300)
plt.close()
print("Generado: grafica_speedup.png")

df_sir = pd.read_csv("estadisticas_paralelo.csv")

fig, (ax1, ax2) = plt.subplots(2, 1, figsize=(10, 7), sharex=True, gridspec_kw={"height_ratios": [2, 1]})

ax1.plot(df_sir["Dia"], df_sir["Susceptibles"] / 1e6, label="Susceptibles (S)", color="#3498db", linewidth=2)
ax1.plot(df_sir["Dia"], df_sir["Infectados"] / 1e6, label="Infectados Activos (I)", color="#e74c3c", linewidth=2.5)
ax1.plot(df_sir["Dia"], df_sir["Recuperados"] / 1e6, label="Recuperados (R)", color="#2ecc71", linewidth=2)
ax1.plot(df_sir["Dia"], df_sir["Muertos"] / 1e6, label="Fallecidos (D)", color="#34495e", linewidth=2)
ax1.set_ylabel("Proporción de Población (Millones)")
ax1.set_title("Dinámica Epidemiológica SIRD en Grilla 1000x1000 (365 días)", fontsize=12, fontweight="bold")
ax1.grid(True, linestyle=":", alpha=0.7)
ax1.legend()

ax2.plot(df_sir["Dia"][1:], df_sir["R_efectivo"][1:], color="#9b59b6", linewidth=2, label="$R_{efectivo}(t)$")
ax2.axhline(1.0, color="red", linestyle="--", linewidth=1, label="Umbral Epidémico ($R_t = 1$)")
ax2.axhline(df_sir["R_efectivo"].iloc[2], color="orange", linestyle=":", linewidth=1.2, label=f"$R_0$ Inicial (Día 1) = {df_sir['R_efectivo'].iloc[2]:.2f}")
ax2.set_xlabel("Días")
ax2.set_ylabel("$R_{efectivo}$")
ax2.grid(True, linestyle=":", alpha=0.7)
ax2.legend()

plt.tight_layout()
plt.savefig("curva_epidemica.png", dpi=300)
plt.close()
print("Generado: curva_epidemica.png")

PALETA = np.array([
    [220, 235, 250],  # 0: S
    [231, 76, 60],    # 1: I
    [46, 204, 113],   # 2: R
    [30, 30, 30]      # 3: D
], dtype=np.uint8)

frames_gif = []
for dia in range(0, 366, 3):
    archivo_sec = f"frames_sec/frame_{dia:03d}.bin"
    archivo_par = f"frames_par/frame_{dia:03d}.bin"
    if not (os.path.exists(archivo_sec) and os.path.exists(archivo_par)):
        continue

    grid_sec = np.fromfile(archivo_sec, dtype=np.uint8).reshape((1000, 1000))
    grid_par = np.fromfile(archivo_par, dtype=np.uint8).reshape((1000, 1000))

    img_sec = Image.fromarray(PALETA[grid_sec]).resize((450, 450), resample=Image.NEAREST)
    img_par = Image.fromarray(PALETA[grid_par]).resize((450, 450), resample=Image.NEAREST)

    lienzo = Image.new("RGB", (930, 520), (255, 255, 255))
    lienzo.paste(img_sec, (10, 60))
    lienzo.paste(img_par, (470, 60))

    draw = ImageDraw.Draw(lienzo)
    fila_stats = df_sir.iloc[dia]
    texto_sup = f"Día {dia:03d} | Infectados: {int(fila_stats['Infectados']):,} | Acumulados: {int(fila_stats['InfectadosAcumulados']):,} | R_eff: {fila_stats['R_efectivo']:.2f}"
    draw.text((20, 10), texto_sup, fill=(0, 0, 0), font=font_header)
    draw.text((130, 35), "Versión Secuencial (1 Hilo)", fill=(20, 20, 120), font=font_sub)
    draw.text((575, 35), "Versión Paralela (4 Hilos + Ghost Cells)", fill=(20, 120, 20), font=font_sub)

    frames_gif.append(lienzo)

if frames_gif:
    frames_gif[0].save(
        "simulacion_side_by_side.gif",
        save_all=True,
        append_images=frames_gif[1:],
        duration=80,
        loop=0
    )
    print("Generado: simulacion_side_by_side.gif (con acentos corregidos)")