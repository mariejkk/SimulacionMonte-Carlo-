# Simulación Epidemiológica SIR/SIRD 2D Paralela en C#

Implementación secuencial y paralela de un autómata celular estocástico **SIR/SIRD** sobre una grilla bidimensional de $1000 \times 1000$ celdas ($1,000,000$ de individuos) durante una ventana temporal de $365$ días. El proyecto implementa descomposición de dominio por bloques horizontales, intercambio de fronteras mediante **celdas fantasma (*ghost cells*)**, sincronización por barreras (`System.Threading.Barrier`), reducción paralela libre de *false sharing* y análisis de escalabilidad fuerte (*Strong Scaling*).

---

## Estructura del Repositorio

```text
ProyectoSIR_Paralelo/
├── Secuencial/
│   ├── Program.cs                  # Implementación secuencial y validación en grilla 10x10
│   └── Secuencial.csproj
├── Paralelo/
│   ├── Program.cs                  # Implementación paralela (bloques + ghost cells + reducción) y benchmarks
│   └── Paralelo.csproj
├── Resultados/
│   ├── estadisticas_secuencial.csv # Evolución diaria (S, I, R, D, acumulados, R_eff) - Secuencial
│   ├── estadisticas_paralelo.csv   # Evolución diaria - Paralelo (validado 100% bit-a-bit idéntico)
│   ├── strong_scaling.csv          # Tiempos, Speed-up y Eficiencia para 1, 2, 4 y 8 hilos
│   ├── grafica_speedup.png         # Gráfica comparativa de Speed-up y Eficiencia Paralela
│   ├── curva_epidemica.png         # Dinámica temporal de compartimentos SIRD y R_efectivo
│   ├── simulacion_side_by_side.gif # Animación comparativa Secuencial vs. Paralelo
│   └── generar_visualizaciones.py  # Script Python para gráficas y animación
├── Documentacion/
│   └── Informe_Tecnico_SIR.md      # Informe técnico de 4 páginas con modelo matemático y análisis
├── ProyectoSIR.slnx                # Solución de .NET
├── .gitignore
└── README.md
```

---

## Modelo Matemático

Cada celda $(r, c)$ de la malla de $1000 \times 1000$ representa un individuo en uno de cuatro estados discretos:
* **Susceptible (`0`):** Individuo sano que puede contraer la enfermedad.
* **Infectado (`1`):** Individuo activo que puede contagiar a sus vecinos.
* **Recuperado (`2`):** Individuo inmunizado tras superar la infección.
* **Fallecido (`3`):** Individuo que muere a causa de la enfermedad.

### Reglas de Transición Diaria (Vecindad de Moore)
En cada paso discreto $t \to t+1$ (con actualización síncrona mediante doble búfer):
1. **Contagio ($S \to I$):** Si una celda susceptible tiene $k \in [0, 8]$ vecinos infectados en su vecindad de Moore, la probabilidad de contagio diario es:
   $$P(S \to I) = 1 - (1 - \beta)^k$$
2. **Muerte o Recuperación ($I \to D$ o $I \to R$):** Un individuo infectado muere con probabilidad diaria $\mu$ o se recupera con probabilidad diaria $\gamma$ ($\mu + \gamma \le 1$).
3. **Estados Absorbentes:** Los estados `Recuperado` y `Fallecido` permanecen invariantes.

### Determinismo y Reproducibilidad
Para garantizar que la ejecución paralela arroje **exactamente los mismos resultados bit a bit** que la secuencial, se utiliza un generador pseudoaleatorio sin estado (*stateless PRNG*) basado en **SplitMix64**, indexado determinísticamente por `(seed, día, fila, columna)`.

---

## Arquitectura Paralela

* **Descomposición de Dominio 1D:** La grilla se divide horizontalmente en $P$ franjas contiguas de $\lfloor N / P \rfloor$ filas asignadas a cada hilo trabajador.
* **Celdas Fantasma (*Ghost Cells*):** Cada hilo opera sobre un sub-arreglo local de tamaño $(\text{filasLocales} + 2) \times N$. Antes de cada día, se copian mediante `Buffer.BlockCopy` la última fila real del bloque superior en la fila halo `0` y la primera fila real del bloque inferior en la fila halo `filasLocales + 1`.
* **Sincronización y Reducción:** Se emplean dos barreras (`Barrier`) por día: la primera asegura la consistencia de las *ghost cells* antes de evaluar vecinos; la segunda ejecuta la acción post-fase para reducir en paralelo los contadores locales (aislados en memoria con *padding* de 64 bytes para evitar *false sharing*) y calcular los infectados acumulados y el número reproductivo efectivo $R_{\text{eff}}(t)$.

---

## Requisitos y Ejecución

### Requisitos Previos
* **.NET SDK 8.0 o superior** (para compilar y ejecutar en modo `Release`).
* **Python 3.10+** con `numpy`, `pandas`, `matplotlib` y `pillow` (para generar gráficas y animación).

### 1. Ejecutar Versión Secuencial
```bash
cd Secuencial
dotnet run -c Release
```
*Ejecuta la validación visual en grilla $10 \times 10$ y la simulación completa de $1000 \times 1000$ a 365 días, exportando `Resultados/estadisticas_secuencial.csv`.*

### 2. Ejecutar Versión Paralela y Benchmarks de Strong Scaling
```bash
cd Paralelo
dotnet run -c Release
```
*Valida la equivalencia bit a bit con `estadisticas_secuencial.csv` y ejecuta 3 repeticiones por configuración (`1, 2, 4, 8` hilos) exportando `Resultados/strong_scaling.csv`.*

### 3. Generar Gráficas y Animación Side-by-Side
```bash
cd Resultados
pip install numpy pandas matplotlib pillow
python generar_visualizaciones.py
```

---

## Resumen de Resultados (*Strong Scaling*)

Resultados experimentales obtenidos en modo `Release` ($1000 \times 1000$ celdas, $365$ días, promedio de 3 ejecuciones):

| Hilos (Cores) | Tiempo Promedio (ms) | Tiempo (s) | Speed-up ($T_1 / T_p$) | Eficiencia Paralela |
| :---: | :---: | :---: | :---: | :---: |
| **1** | 1551.51 | 1.552 | 1.00x | 100.0% |
| **2** | 842.92 | 0.843 | 1.84x | 92.0% |
| **4** | 565.54 | 0.566 | 2.74x | 68.6% |
| **8** | 390.92 | 0.391 | 3.97x | 49.6% |

### Validación Visual (Secuencial vs. Paralelo)
![Simulación Side-by-Side](Resultados/simulacion_side_by_side.gif)
