# Simulación Epidemiológica SIR/SIRD 2D Paralela en C#

Implementación secuencial y paralela de un autómata celular estocástico **SIR/SIRD** sobre una grilla bidimensional de $1000 \times 1000$ celdas ($1,000,000$ de individuos) durante una ventana temporal de $365$ días. El proyecto implementa descomposición de dominio 1D por bloques horizontales, intercambio de fronteras mediante **celdas fantasma (*ghost cells*)**, sincronización por barreras (`System.Threading.Barrier`), reducción paralela libre de *false sharing* y análisis de escalabilidad fuerte (*Strong Scaling*).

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
│   ├── estadisticas_paralelo.csv   # Evolución diaria - Paralelo (validado 100% bit-a-bit en 2, 4 y 8 hilos)
│   ├── strong_scaling.csv          # Tiempos, Speed-up (vs. Seq y vs. 1H) y Eficiencia para 1, 2, 4 y 8 hilos
│   ├── grafica_speedup.png         # Gráfica comparativa de Speed-up y Eficiencia Paralela
│   ├── curva_epidemica.png         # Dinámica temporal de compartimentos SIRD y R_efectivo
│   ├── simulacion_side_by_side.gif # Animación comparativa Secuencial vs. Paralelo
│   └── generar_visualizaciones.py  # Script Python para gráficas y animación
├── Documentacion/
│   └── Informe_Tecnico_SIR.pdf     # Informe técnico de 4 páginas con modelo matemático y análisis
├── ProyectoSIR.slnx                # Solución de .NET
├── .gitignore
└── README.md
```

---

## Modelo Matemático

Cada celda $(r, c)$ de la malla de $1000 \times 1000$ representa un individuo en uno de cuatro estados discretos (`byte`):
* **Susceptible (`0`):** Individuo sano susceptible de contraer la infección.
* **Infectado (`1`):** Individuo portador activo que contagia a sus vecinos adyacentes.
* **Recuperado (`2`):** Individuo inmunizado tras superar la infección (estado absorbente).
* **Fallecido (`3`):** Individuo que muere a causa de la enfermedad (estado absorbente).

### Reglas de Transición Diaria y Condiciones de Borde
En cada paso discreto $t \to t+1$ (actualización síncrona mediante doble búfer) con parámetros $\beta = 0.08$, $\gamma = 0.10$ y $\mu = 0.005$:
1. **Contagio ($S \to I$):** Evaluando la **vecindad de Moore** (hasta $k \in [0, 8]$ vecinos infectados), la probabilidad diaria de contagio es:
   $$P(S \to I \mid k) = 1 - (1 - \beta)^k$$
2. **Muerte o Recuperación ($I \to D$ o $I \to R$):** Un individuo infectado muere con probabilidad diaria $\mu = 0.005$, se recupera con probabilidad $\gamma = 0.10$, o permanece infectado con probabilidad $1 - \mu - \gamma = 0.895$.
3. **Condiciones de Borde:** Se aplican **condiciones de frontera fijas absorbentes (tipo Dirichlet nulo)**: las coordenadas fuera de $[0, N-1]^2$ se consideran inertes (estado `0`, no contribuyen con contagios).
4. **Métricas $R_0$ y $R_{\text{eff}}(t)$:** Aproximando $R_{\text{eff}}(t) = \frac{\Delta I_t}{I_{t-1}(\gamma + \mu)}$ con periodo infeccioso medio $\tau = \frac{1}{\gamma + \mu} \approx 9.52\text{ días}$, se obtienen:
   * **$R_0$ Teórico ($6.10$):** Límite analítico bajo mezcla homogénea en vecindad de Moore ($8\beta / (\gamma + \mu)$).
   * **$R_0$ Empírico Inicial ($5.9322$, Día 1):** Valor de $R_{\text{eff}}(1)$ registrado con el $99.9\%$ de la población susceptible ($S_0 = 999,000$).

### Determinismo y Reproducibilidad
Para garantizar que la ejecución paralela arroje **exactamente los mismos resultados bit a bit** que la secuencial (validado en **2, 4 y 8 hilos**), se utiliza un generador pseudoaleatorio sin estado (*stateless PRNG*) basado en **SplitMix64**, indexado determinísticamente por `(seed, día, fila, columna)`.

---

## Arquitectura Paralela

* **Descomposición de Dominio 1D:** La grilla se divide horizontalmente en $P$ franjas contiguas de $\lfloor N / P \rfloor$ filas asignadas a cada hilo trabajador (`System.Threading.Thread`).
* **Celdas Fantasma (*Ghost Cells*):** Cada hilo opera sobre un sub-arreglo local de tamaño $(\text{filasLocales} + 2) \times N$. Antes de cada día, se copian mediante `Buffer.BlockCopy` ($1,000\text{ bytes}$ por frontera) la última fila real del bloque superior en la fila halo `0` y la primera fila real del bloque inferior en la fila halo `filasLocales + 1`.
* **Sincronización y Reducción:** Se emplean dos barreras (`System.Threading.Barrier`) por día ($730$ fases de barrera por hilo durante los $365$ días): la primera sincroniza las *ghost cells* antes de evaluar vecinos; la segunda ejecuta la acción post-fase para reducir los contadores locales (aislados en memoria con *padding* de 64 bytes para evitar *false sharing*) e intercambiar referencias de doble búfer en $O(1)$.

---

## Resultados Experimentales y Dinámica del Brote

### Entorno de Ejecución
* **Procesador:** AMD Ryzen 7 8840HS w/ Radeon 780M Graphics (8 núcleos físicos / 16 procesadores lógicos SMT, 3.30 GHz; cachés L1 512 KB, L2 8.0 MB, L3 16.0 MB)
* **Memoria RAM:** 16 GB (15.3 GB utilizables)
* **Sistema Operativo / Runtime:** Windows 11 (64 bits) | .NET 10.0 (compilado en modo `Release`)

### Tabla de *Strong Scaling* ($1000 \times 1000$ celdas, $365$ días, promedio de 3 corridas puras)

| Configuración | Tiempo (ms) | Tiempo (s) | Speed-up vs. Secuencial ($T_{\text{seq}}/T_p$) | Speed-up vs. 1 Hilo ($T_1/T_p$) | Eficiencia Paralela |
| :--- | :---: | :---: | :---: | :---: | :---: |
| **Secuencial Real** | 1534.01 | 1.534 | 1.00x | — | 100.0% |
| **1 Hilo (Paralelo)** | 1423.84 | 1.424 | 1.08x | 1.00x | 107.7% |
| **2 Hilos** | 774.23 | 0.774 | 1.98x | 1.84x | 99.1% |
| **4 Hilos** | 494.07 | 0.494 | 3.10x | 2.88x | 77.6% |
| **8 Hilos** | 319.91 | 0.320 | 4.80x | 4.45x | 59.9% |

* **Interpretación del *Speed-up*:** Con 2 hilos el escalamiento es casi lineal ($99.1\%$). Al utilizar los 8 núcleos físicos se alcanza **$4.80\times$** frente al secuencial real ($319.91\text{ ms}$), acotado al $59.9\%$ de eficiencia por las $730$ fases de barrera (Ley de Amdahl) y la saturación del ancho de banda de memoria (*memory-bound*).
* **Resumen Epidemiológico (Semilla `20260515`):** Pico máximo de **$121,880$ infectados activos en el Día 61**. Al cierre del Día 365, un total de **$988,947$ personas contrajeron la enfermedad** ($941,778$ recuperadas y $47,169$ fallecidas), mientras que $11,053$ susceptibles permanecieron sin contagiarse.

---

## Instrucciones de Ejecución

### 1. Ejecutar Versión Secuencial (Baseline Puro y Validación $10 \times 10$)
```bash
cd Secuencial
dotnet run -c Release
```

### 2. Ejecutar Versión Paralela, Validación (2, 4, 8 hilos) y Strong Scaling
```bash
cd ../Paralelo
dotnet run -c Release
```

### 3. Generar Gráficas y Animación Side-by-Side
```bash
cd ../Resultados
pip install numpy pandas matplotlib pillow
python generar_visualizaciones.py
```

### Validación Visual (Secuencial vs. Paralelo)
![Simulación Side-by-Side](Resultados/simulacion_side_by_side.gif)
