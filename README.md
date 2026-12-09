# Simulación epidemiológica SIRD 2D en C#

Proyecto de simulación estocástica de una enfermedad en una grilla de **1000 × 1000 celdas (1 000 000 de individuos)** durante **365 días**. Incluye versiones secuencial y paralela, comparación de resultados y pruebas de escalabilidad fuerte (*strong scaling*).

> **Modelo:** aunque la práctica lo denomina SIR, esta implementación utiliza cuatro estados: Susceptible (S), Infectado (I), Recuperado (R) y Fallecido (D); por tanto, es un modelo SIRD.

## Estructura

```text
ProyectoSIR_Paralelo/
├── Secuencial/       # Implementación secuencial
├── Paralelo/         # Implementación paralela y benchmarks
├── Resultados/       # CSV, gráficas, GIF y script de visualización
└── ProyectoSIR.slnx
```

## Modelo y parámetros

Cada celda representa una persona. Se consideran los ocho vecinos de Moore y la actualización diaria es síncrona mediante doble búfer.

Si una persona susceptible tiene `k` vecinos infectados:

\[
P(S\rightarrow I)=1-(1-\beta)^k
\]

Los infectados pueden recuperarse con probabilidad diaria `γ` o fallecer con probabilidad `μ`. Recuperados y fallecidos son estados permanentes.

| Parámetro | Valor |
|---|---:|
| Grilla | 1000 × 1000 |
| Duración | 365 días |
| β (contagio) | 0.08 |
| γ (recuperación) | 0.10 |
| μ (muerte) | 0.005 |
| Proporción inicial infectada | 0.001 (0.1 %) |
| Semilla | 20260515 |

Se utiliza un generador pseudoaleatorio determinista basado en SplitMix64, indexado por semilla, día, fila y columna, para permitir la comparación reproducible entre versiones.

## Implementación paralela

La grilla se divide en bloques horizontales asignados a distintos hilos. Cada bloque utiliza **ghost cells** para intercambiar las filas de frontera con los bloques vecinos. Las barreras sincronizan el intercambio y la actualización diaria. Cada hilo calcula estadísticas locales que luego se combinan para obtener los totales globales.

## Requisitos

- **.NET SDK 10.0** (los proyectos tienen como destino `net10.0`).
- **Python 3** y las bibliotecas `numpy`, `pandas`, `matplotlib` y `pillow` para generar las visualizaciones.

## Ejecución

Ejecuta los comandos desde la carpeta `ProyectoSIR_Paralelo/`.

1. **Versión secuencial** — genera las estadísticas de referencia:

   ```bash
   cd Secuencial
   dotnet run -c Release
   ```

2. **Versión paralela** — valida resultados y ejecuta pruebas con 1, 2, 4 y 8 hilos:

   ```bash
   cd ../Paralelo
   dotnet run -c Release
   ```

   Ejecuta primero la versión secuencial para disponer del CSV de referencia.

3. **Gráficas y animación**:

   ```bash
   cd ../Resultados
   python -m pip install numpy pandas matplotlib pillow
   python generar_visualizaciones.py
   ```

## Resultados de strong scaling

Valores registrados en `Resultados/strong_scaling.csv` (promedio de tres ejecuciones):

| Hilos | Tiempo paralelo (s) | Speed-up vs. 1 hilo |
|---:|---:|---:|
| 1 | 1.4238 | 1.00× |
| 2 | 0.7742 | 1.84× |
| 4 | 0.4941 | 2.88× |
| 8 | 0.3199 | 4.45× |

El speed-up se calcula como `T(1 hilo) / T(p hilos)`. Los tiempos dependen del hardware y de la carga del sistema. El CSV también contiene la comparación frente al tiempo secuencial.

## Archivos principales de resultados

- `estadisticas_secuencial.csv` y `estadisticas_paralelo.csv`: estadísticas diarias de ambas versiones.
- `strong_scaling.csv`: tiempos y métricas de escalabilidad.
- `grafica_speedup.png` y `curva_epidemica.png`: gráficas de resultados.
- `simulacion_side_by_side.gif`: comparación animada secuencial/paralela.
- `generar_visualizaciones.py`: script para generar gráficas y GIF.

## Validación y consideraciones

Los CSV secuencial y paralelo incluidos contienen las mismas estadísticas diarias. El programa paralelo realiza comparaciones con la versión secuencial para las configuraciones de 2, 4 y 8 hilos. El valor teórico aproximado de `R₀` calculado en el programa no debe confundirse con `R_efectivo`, que es una métrica registrada durante la simulación.

La simulación es un modelo simplificado de propagación local; sus resultados dependen de los parámetros, la semilla y las condiciones de ejecución.
