using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace Paralelo
{
    public enum Estado : byte
    {
        Susceptible = 0,
        Infectado = 1,
        Recuperado = 2,
        Muerto = 3
    }

    public static class DeterministaRng
    {
        public static double NextDouble(ulong seed, int dia, int fila, int col)
        {
            ulong z = seed;
            z += (ulong)dia * 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z += (ulong)fila * 0x94D049BB133111EBUL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z += (ulong)col * 0xD6E8FEB86659FD93UL;
            z = (z ^ (z >> 31)) * 0x9E3779B97F4A7C15UL;
            z ^= (z >> 31);

            return (z >> 11) * (1.0 / (1UL << 53));
        }
    }

    public class SimuladorSIRParalelo
    {
        private readonly int _filas;
        private readonly int _columnas;
        private readonly double _beta;
        private readonly double _gamma;
        private readonly double _mu;
        private readonly ulong _seed;
        private readonly int _numHilos;

        private readonly byte[][] _bloquesActuales;
        private readonly byte[][] _bloquesSiguientes;
        private readonly int[] _inicioFilaGlobal;
        private readonly int[] _cantidadFilasLocales;

        public SimuladorSIRParalelo(int filas, int columnas, double beta, double gamma, double mu, ulong seed, int numHilos)
        {
            _filas = filas;
            _columnas = columnas;
            _beta = beta;
            _gamma = gamma;
            _mu = mu;
            _seed = seed;
            _numHilos = numHilos;

            _bloquesActuales = new byte[numHilos][];
            _bloquesSiguientes = new byte[numHilos][];
            _inicioFilaGlobal = new int[numHilos];
            _cantidadFilasLocales = new int[numHilos];

            int baseFilas = filas / numHilos;
            int resto = filas % numHilos;
            int filaActual = 0;

            for (int t = 0; t < numHilos; t++)
            {
                int filasHilo = baseFilas + (t < resto ? 1 : 0);
                _inicioFilaGlobal[t] = filaActual;
                _cantidadFilasLocales[t] = filasHilo;

                int tamanoConGhost = (filasHilo + 2) * columnas;
                _bloquesActuales[t] = new byte[tamanoConGhost];
                _bloquesSiguientes[t] = new byte[tamanoConGhost];

                filaActual += filasHilo;
            }
        }

        public void InicializarPoblacionParalelo(double proporcionInfectadosIniciales)
        {
            Thread[] hilos = new Thread[_numHilos];
            for (int t = 0; t < _numHilos; t++)
            {
                int tid = t;
                hilos[t] = new Thread(() =>
                {
                    int inicioGlobal = _inicioFilaGlobal[tid];
                    int filasLocales = _cantidadFilasLocales[tid];
                    byte[] bloque = _bloquesActuales[tid];

                    for (int lr = 1; lr <= filasLocales; lr++)
                    {
                        int globalR = inicioGlobal + (lr - 1);
                        int rowOffset = lr * _columnas;
                        for (int c = 0; c < _columnas; c++)
                        {
                            double u = DeterministaRng.NextDouble(_seed, 0, globalR, c);
                            bloque[rowOffset + c] = u < proporcionInfectadosIniciales
                                ? (byte)Estado.Infectado
                                : (byte)Estado.Susceptible;
                        }
                    }
                });
                hilos[t].Start();
            }

            foreach (var h in hilos) h.Join();
        }

        private void IntercambiarGhostCells(int tid)
        {
            int filasLocales = _cantidadFilasLocales[tid];
            byte[] miBloque = _bloquesActuales[tid];

            if (tid > 0 && _cantidadFilasLocales[tid - 1] > 0)
            {
                byte[] bloqueSuperior = _bloquesActuales[tid - 1];
                int ultimaFilaRealSuperior = _cantidadFilasLocales[tid - 1];
                Buffer.BlockCopy(
                    src: bloqueSuperior,
                    srcOffset: ultimaFilaRealSuperior * _columnas,
                    dst: miBloque,
                    dstOffset: 0,
                    count: _columnas);
            }
            else
            {
                Array.Clear(miBloque, 0, _columnas);
            }

            if (tid < _numHilos - 1 && _cantidadFilasLocales[tid + 1] > 0)
            {
                byte[] bloqueInferior = _bloquesActuales[tid + 1];

                Buffer.BlockCopy(
                    src: bloqueInferior,
                    srcOffset: 1 * _columnas,
                    dst: miBloque,
                    dstOffset: (filasLocales + 1) * _columnas,
                    count: _columnas);
            }
            else
            {
                Array.Clear(miBloque, (filasLocales + 1) * _columnas, _columnas);
            }
        }

        private static int ContarVecinosInfectadosLocal(byte[] bloque, int columnas, int lr, int c)
        {
            int infectados = 0;
            int cMin = c > 0 ? c - 1 : 0;
            int cMax = c < columnas - 1 ? c + 1 : columnas - 1;

            for (int nr = lr - 1; nr <= lr + 1; nr++)
            {
                int rowOffset = nr * columnas;
                for (int nc = cMin; nc <= cMax; nc++)
                {
                    if (nr == lr && nc == c) continue;
                    if (bloque[rowOffset + nc] == (byte)Estado.Infectado)
                    {
                        infectados++;
                    }
                }
            }
            return infectados;
        }

        public void EjecutarSimulacion(int dias, string? rutaCsvEstadisticas = null, string? rutaCarpetaFrames = null)
        {
            var sbCsv = rutaCsvEstadisticas != null ? new StringBuilder() : null;
            sbCsv?.AppendLine("Dia,Susceptibles,Infectados,Recuperados,Muertos,NuevosContagios,InfectadosAcumulados,R_efectivo");

            const int PADDING = 8;
            long[] parcialS = new long[_numHilos * PADDING];
            long[] parcialI = new long[_numHilos * PADDING];
            long[] parcialR = new long[_numHilos * PADDING];
            long[] parcialD = new long[_numHilos * PADDING];
            long[] parcialNuevos = new long[_numHilos * PADDING];

            ContarEstadosIniciales(out long s0, out long i0, out long r0, out long d0);
            long infectadosAcumulados = i0;
            long infectadosPrevios = i0;

            sbCsv?.AppendLine(FormatearLineaCsv(0, s0, i0, r0, d0, i0, infectadosAcumulados, 0.0));

            if (rutaCarpetaFrames != null)
            {
                Directory.CreateDirectory(rutaCarpetaFrames);
                GuardarFrameCompleto(Path.Combine(rutaCarpetaFrames, "frame_000.bin"));
            }

            int diaActual = 1;

            using var barreraGhost = new Barrier(_numHilos);

            using var barreraFinDia = new Barrier(_numHilos, _ =>
            {
                long totalS = 0, totalI = 0, totalR = 0, totalD = 0, totalNuevos = 0;

                for (int t = 0; t < _numHilos; t++)
                {
                    int idx = t * PADDING;
                    totalS += parcialS[idx];
                    totalI += parcialI[idx];
                    totalR += parcialR[idx];
                    totalD += parcialD[idx];
                    totalNuevos += parcialNuevos[idx];
                }

                for (int t = 0; t < _numHilos; t++)
                {
                    (_bloquesActuales[t], _bloquesSiguientes[t]) = (_bloquesSiguientes[t], _bloquesActuales[t]);
                }

                infectadosAcumulados += totalNuevos;
                double rEfectivo = infectadosPrevios > 0
                    ? (double)totalNuevos / (infectadosPrevios * (_gamma + _mu))
                    : 0.0;

                infectadosPrevios = totalI;

                sbCsv?.AppendLine(FormatearLineaCsv(diaActual, totalS, totalI, totalR, totalD, totalNuevos, infectadosAcumulados, rEfectivo));

                if (rutaCarpetaFrames != null)
                {
                    GuardarFrameCompleto(Path.Combine(rutaCarpetaFrames, $"frame_{diaActual:D3}.bin"));
                }

                diaActual++;
            });

            Thread[] workers = new Thread[_numHilos];
            for (int t = 0; t < _numHilos; t++)
            {
                int tid = t;
                workers[t] = new Thread(() =>
                {
                    int inicioGlobal = _inicioFilaGlobal[tid];
                    int filasLocales = _cantidadFilasLocales[tid];
                    int statsIdx = tid * PADDING;

                    for (int dia = 1; dia <= dias; dia++)
                    {

                        IntercambiarGhostCells(tid);
                        barreraGhost.SignalAndWait();

                        byte[] actual = _bloquesActuales[tid];
                        byte[] siguiente = _bloquesSiguientes[tid];

                        long locS = 0, locI = 0, locR = 0, locD = 0, locNuevos = 0;

                        for (int lr = 1; lr <= filasLocales; lr++)
                        {
                            int globalR = inicioGlobal + (lr - 1);
                            int rowOffset = lr * _columnas;

                            for (int c = 0; c < _columnas; c++)
                            {
                                int idx = rowOffset + c;
                                byte estadoActual = actual[idx];
                                byte estadoNuevo = estadoActual;

                                if (estadoActual == (byte)Estado.Susceptible)
                                {
                                    int k = ContarVecinosInfectadosLocal(actual, _columnas, lr, c);
                                    if (k > 0)
                                    {
                                        double probContagio = 1.0 - Math.Pow(1.0 - _beta, k);
                                        double u = DeterministaRng.NextDouble(_seed, dia, globalR, c);
                                        if (u < probContagio)
                                        {
                                            estadoNuevo = (byte)Estado.Infectado;
                                            locNuevos++;
                                        }
                                    }
                                }
                                else if (estadoActual == (byte)Estado.Infectado)
                                {
                                    double u = DeterministaRng.NextDouble(_seed, dia, globalR, c);
                                    if (u < _mu)
                                    {
                                        estadoNuevo = (byte)Estado.Muerto;
                                    }
                                    else if (u < _mu + _gamma)
                                    {
                                        estadoNuevo = (byte)Estado.Recuperado;
                                    }
                                }

                                siguiente[idx] = estadoNuevo;

                                switch ((Estado)estadoNuevo)
                                {
                                    case Estado.Susceptible: locS++; break;
                                    case Estado.Infectado: locI++; break;
                                    case Estado.Recuperado: locR++; break;
                                    case Estado.Muerto: locD++; break;
                                }
                            }
                        }

                        parcialS[statsIdx] = locS;
                        parcialI[statsIdx] = locI;
                        parcialR[statsIdx] = locR;
                        parcialD[statsIdx] = locD;
                        parcialNuevos[statsIdx] = locNuevos;

                        barreraFinDia.SignalAndWait();
                    }
                });
                workers[t].Start();
            }

            foreach (var w in workers) w.Join();

            if (rutaCsvEstadisticas != null && sbCsv != null)
            {
                File.WriteAllText(rutaCsvEstadisticas, sbCsv.ToString());
            }
        }

        private void ContarEstadosIniciales(out long s, out long i, out long r, out long d)
        {
            s = i = r = d = 0;
            for (int t = 0; t < _numHilos; t++)
            {
                int filasLocales = _cantidadFilasLocales[t];
                byte[] bloque = _bloquesActuales[t];
                for (int lr = 1; lr <= filasLocales; lr++)
                {
                    int rowOffset = lr * _columnas;
                    for (int c = 0; c < _columnas; c++)
                    {
                        switch ((Estado)bloque[rowOffset + c])
                        {
                            case Estado.Susceptible: s++; break;
                            case Estado.Infectado: i++; break;
                            case Estado.Recuperado: r++; break;
                            case Estado.Muerto: d++; break;
                        }
                    }
                }
            }
        }

        private void GuardarFrameCompleto(string ruta)
        {
            using var fs = new FileStream(ruta, FileMode.Create, FileAccess.Write);
            for (int t = 0; t < _numHilos; t++)
            {
                int filasLocales = _cantidadFilasLocales[t];
                if (filasLocales > 0)
                {
                    fs.Write(_bloquesActuales[t], 1 * _columnas, filasLocales * _columnas);
                }
            }
        }

        private static string FormatearLineaCsv(int dia, long s, long i, long r, long d, long nuevos, long acum, double rEff)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{0},{1},{2},{3},{4},{5},{6},{7:F4}",
                dia, s, i, r, d, nuevos, acum, rEff);
        }
    }

    class Program
    {
        static int ObtenerNucleosFisicos()
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    var psi = new ProcessStartInfo("powershell", "-NoProfile -Command \"(Get-CimInstance Win32_Processor | Measure-Object -Property NumberOfCores -Sum).Sum\"")
                    {
                        RedirectStandardOutput = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using var proc = Process.Start(psi);
                    string output = proc!.StandardOutput.ReadToEnd().Trim();
                    proc.WaitForExit();
                    if (int.TryParse(output, out int cores) && cores > 0) return cores;
                }
            }
            catch { }
            return Environment.ProcessorCount / 2;
        }

        static void Main(string[] args)
        {
            const int FILAS = 1000;
            const int COLUMNAS = 1000;
            const int DIAS = 365;
            const ulong SEED = 20260515UL;
            const double BETA = 0.08;
            const double GAMMA = 0.10;
            const double MU = 0.005;
            const double INFECTADOS_INICIALES = 0.001;

            int hilosLogicos = Environment.ProcessorCount;
            int nucleosFisicos = ObtenerNucleosFisicos();
            Console.WriteLine($"Hardware detectado -> Núcleos físicos: {nucleosFisicos} | Procesadores lógicos (SMT): {hilosLogicos}");

            Console.WriteLine("\n=== 1. VALIDACIÓN DE EXACTITUD BIT-A-BIT (2, 4 y 8 hilos vs Secuencial) ===");
            string rutaSec = "../Resultados/estadisticas_secuencial.csv";
            string contenidoSec = File.Exists(rutaSec) ? File.ReadAllText(rutaSec) : "";

            foreach (int hVal in new[] { 2, 4, 8 })
            {
                var simVal = new SimuladorSIRParalelo(FILAS, COLUMNAS, BETA, GAMMA, MU, SEED, numHilos: hVal);
                simVal.InicializarPoblacionParalelo(INFECTADOS_INICIALES);
                simVal.EjecutarSimulacion(DIAS, "../Resultados/estadisticas_paralelo.csv", rutaCarpetaFrames: null);

                if (!string.IsNullOrEmpty(contenidoSec))
                {
                    string contenidoPar = File.ReadAllText("../Resultados/estadisticas_paralelo.csv");
                    bool ok = contenidoSec == contenidoPar;
                    Console.WriteLine($"  -> Validación con {hVal} hilos: {(ok ? "IDÉNTICO 100% BIT-A-BIT" : "ERROR: DIFIERE")}");
                }
            }

            var lineas = File.ReadAllLines("../Resultados/estadisticas_paralelo.csv");
            var dia1 = lineas[2].Split(',');
            double r0Teorico = (8.0 * BETA) / (GAMMA + MU);
            Console.WriteLine($"\n=== 2. ESTIMACIÓN DE R0 ===");
            Console.WriteLine($"  -> R0 Teórico (8 * beta / (gamma + mu)): {r0Teorico:F2}");
            Console.WriteLine($"  -> R0 Empírico Inicial (Día 1):          {dia1[7]}");

            Console.WriteLine("\n=== 3. EXPERIMENTOS DE STRONG SCALING (1, 2, 4, 8 hilos) ===");
            var warmup = new SimuladorSIRParalelo(200, 200, BETA, GAMMA, MU, SEED, 2);
            warmup.InicializarPoblacionParalelo(INFECTADOS_INICIALES);
            warmup.EjecutarSimulacion(10);

            double tiempoSecuencialRealMs = File.Exists("../Resultados/tiempo_secuencial.txt")
                ? double.Parse(File.ReadAllText("../Resultados/tiempo_secuencial.txt"), CultureInfo.InvariantCulture)
                : 0.0;

            int[] configuracionesHilos = { 1, 2, 4, 8 };
            var sbScaling = new StringBuilder();
            sbScaling.AppendLine("Hilos,Nucleos_Fisicos,Hilos_Logicos,Tiempo_Secuencial_ms,Tiempo_Paralelo_ms,Tiempo_s,Speedup_vs_Seq,Speedup_vs_1Hilo,Eficiencia_vs_Seq");

            double tiempoBase1Hilo = 0;

            foreach (int hilos in configuracionesHilos)
            {
                const int REPETICIONES = 3;
                double sumaMs = 0;

                for (int rep = 0; rep < REPETICIONES; rep++)
                {
                    var sim = new SimuladorSIRParalelo(FILAS, COLUMNAS, BETA, GAMMA, MU, SEED, hilos);
                    sim.InicializarPoblacionParalelo(INFECTADOS_INICIALES);

                    var sw = Stopwatch.StartNew();
                    sim.EjecutarSimulacion(DIAS);
                    sw.Stop();

                    sumaMs += sw.Elapsed.TotalMilliseconds;
                }

                double promedioMs = sumaMs / REPETICIONES;
                if (hilos == 1) tiempoBase1Hilo = promedioMs;
                if (tiempoSecuencialRealMs <= 0) tiempoSecuencialRealMs = tiempoBase1Hilo;

                double speedupVsSeq = tiempoSecuencialRealMs / promedioMs;
                double speedupVs1Hilo = tiempoBase1Hilo / promedioMs;
                double eficienciaVsSeq = speedupVsSeq / hilos;

                Console.WriteLine($"Hilos: {hilos} | Tiempo: {promedioMs,7:F2} ms | Speedup (vs Seq): {speedupVsSeq:F2}x | Speedup (vs 1H): {speedupVs1Hilo:F2}x | Eficiencia: {eficienciaVsSeq * 100:F1}%");
                sbScaling.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3:F2},{4:F2},{5:F4},{6:F4},{7:F4},{8:F4}",
                    hilos, nucleosFisicos, hilosLogicos, tiempoSecuencialRealMs, promedioMs, promedioMs / 1000.0, speedupVsSeq, speedupVs1Hilo, eficienciaVsSeq));
            }

            File.WriteAllText("../Resultados/strong_scaling.csv", sbScaling.ToString());
            Console.WriteLine("\nCSV actualizado exportado a Resultados/strong_scaling.csv");
        }
    }
}