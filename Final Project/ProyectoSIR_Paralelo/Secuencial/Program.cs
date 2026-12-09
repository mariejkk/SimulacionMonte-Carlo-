using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace Secuencial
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

    public class SimuladorSIRSecuencial
    {
        private readonly int _filas;
        private readonly int _columnas;
        private readonly double _beta;  
        private readonly double _gamma; 
        private readonly double _mu;    
        private readonly ulong _seed;

        private byte[] _gridActual;
        private byte[] _gridSiguiente;

        public SimuladorSIRSecuencial(int filas, int columnas, double beta, double gamma, double mu, ulong seed)
        {
            _filas = filas;
            _columnas = columnas;
            _beta = beta;
            _gamma = gamma;
            _mu = mu;
            _seed = seed;

            _gridActual = new byte[filas * columnas];
            _gridSiguiente = new byte[filas * columnas];
        }

        public void InicializarPoblacion(double proporcionInfectadosIniciales)
        {
            for (int r = 0; r < _filas; r++)
            {
                for (int c = 0; c < _columnas; c++)
                {
                    double u = DeterministaRng.NextDouble(_seed, 0, r, c);
                    _gridActual[r * _columnas + c] = u < proporcionInfectadosIniciales
                        ? (byte)Estado.Infectado
                        : (byte)Estado.Susceptible;
                }
            }
        }

        private int ContarVecinosInfectados(int r, int c)
        {
            int infectados = 0;
            int rMin = Math.Max(0, r - 1);
            int rMax = Math.Min(_filas - 1, r + 1);
            int cMin = Math.Max(0, c - 1);
            int cMax = Math.Min(_columnas - 1, c + 1);

            for (int nr = rMin; nr <= rMax; nr++)
            {
                int rowOffset = nr * _columnas;
                for (int nc = cMin; nc <= cMax; nc++)
                {
                    if (nr == r && nc == c) continue;
                    if (_gridActual[rowOffset + nc] == (byte)Estado.Infectado)
                    {
                        infectados++;
                    }
                }
            }
            return infectados;
        }

        public void EjecutarSimulacion(int dias, string rutaCsvEstadisticas, string? rutaCarpetaFrames = null, bool imprimirGrilla = false)
        {
            var sbCsv = new StringBuilder();
            sbCsv.AppendLine("Dia,Susceptibles,Infectados,Recuperados,Muertos,NuevosContagios,InfectadosAcumulados,R_efectivo");

            long infectadosAcumulados = 0;

            ContarEstados(out long s0, out long i0, out long r0, out long d0);
            infectadosAcumulados = i0;
            sbCsv.AppendLine(FormatearLineaCsv(0, s0, i0, r0, d0, i0, infectadosAcumulados, 0.0));

            if (imprimirGrilla)
            {
                Console.WriteLine("--- DÍA 0 ---");
                ImprimirEnConsola();
            }

            if (rutaCarpetaFrames != null)
            {
                Directory.CreateDirectory(rutaCarpetaFrames);
                GuardarFrameBinario(Path.Combine(rutaCarpetaFrames, "frame_000.bin"));
            }

            for (int dia = 1; dia <= dias; dia++)
            {
                long nuevosContagiosDia = 0;
                long susceptiblesDia = 0;
                long infectadosDia = 0;
                long recuperadosDia = 0;
                long muertosDia = 0;

                long infectadosPrevios = i0;

                for (int r = 0; r < _filas; r++)
                {
                    int rowOffset = r * _columnas;
                    for (int c = 0; c < _columnas; c++)
                    {
                        int idx = rowOffset + c;
                        byte estadoActual = _gridActual[idx];
                        byte estadoNuevo = estadoActual;

                        if (estadoActual == (byte)Estado.Susceptible)
                        {
                            int k = ContarVecinosInfectados(r, c);
                            if (k > 0)
                            {
                                double probContagio = 1.0 - Math.Pow(1.0 - _beta, k);
                                double u = DeterministaRng.NextDouble(_seed, dia, r, c);
                                if (u < probContagio)
                                {
                                    estadoNuevo = (byte)Estado.Infectado;
                                    nuevosContagiosDia++;
                                }
                            }
                        }
                        else if (estadoActual == (byte)Estado.Infectado)
                        {
                            double u = DeterministaRng.NextDouble(_seed, dia, r, c);
                            if (u < _mu)
                            {
                                estadoNuevo = (byte)Estado.Muerto;
                            }
                            else if (u < _mu + _gamma)
                            {
                                estadoNuevo = (byte)Estado.Recuperado;
                            }
                        }

                        _gridSiguiente[idx] = estadoNuevo;

                        switch ((Estado)estadoNuevo)
                        {
                            case Estado.Susceptible: susceptiblesDia++; break;
                            case Estado.Infectado: infectadosDia++; break;
                            case Estado.Recuperado: recuperadosDia++; break;
                            case Estado.Muerto: muertosDia++; break;
                        }
                    }
                }

                (_gridActual, _gridSiguiente) = (_gridSiguiente, _gridActual);

                infectadosAcumulados += nuevosContagiosDia;

                double rEfectivo = infectadosPrevios > 0
                    ? (double)nuevosContagiosDia / (infectadosPrevios * (_gamma + _mu))
                    : 0.0;

                i0 = infectadosDia; 

                sbCsv.AppendLine(FormatearLineaCsv(dia, susceptiblesDia, infectadosDia, recuperadosDia, muertosDia, nuevosContagiosDia, infectadosAcumulados, rEfectivo));

                if (imprimirGrilla && (dia <= 5 || dia == dias))
                {
                    Console.WriteLine($"--- DÍA {dia} (Nuevos: {nuevosContagiosDia}, R_eff: {rEfectivo:F2}) ---");
                    ImprimirEnConsola();
                }

                if (rutaCarpetaFrames != null)
                {
                    GuardarFrameBinario(Path.Combine(rutaCarpetaFrames, $"frame_{dia:D3}.bin"));
                }
            }

            File.WriteAllText(rutaCsvEstadisticas, sbCsv.ToString());
        }

        private void ContarEstados(out long s, out long i, out long r, out long d)
        {
            s = i = r = d = 0;
            for (int idx = 0; idx < _gridActual.Length; idx++)
            {
                switch ((Estado)_gridActual[idx])
                {
                    case Estado.Susceptible: s++; break;
                    case Estado.Infectado: i++; break;
                    case Estado.Recuperado: r++; break;
                    case Estado.Muerto: d++; break;
                }
            }
        }

        private string FormatearLineaCsv(int dia, long s, long i, long r, long d, long nuevos, long acum, double rEff)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{0},{1},{2},{3},{4},{5},{6},{7:F4}",
                dia, s, i, r, d, nuevos, acum, rEff);
        }

        private void GuardarFrameBinario(string ruta)
        {
            File.WriteAllBytes(ruta, _gridActual);
        }

        private void ImprimirEnConsola()
        {
            char[] simbolos = { '.', 'I', 'R', 'X' };
            for (int r = 0; r < _filas; r++)
            {
                for (int c = 0; c < _columnas; c++)
                {
                    Console.Write(simbolos[_gridActual[r * _columnas + c]] + " ");
                }
                Console.WriteLine();
            }
            Console.WriteLine();
        }
    }

    class Program
    {
        static void Main(string[] args)
        {
            const ulong SEED = 20260515UL;
            const double BETA = 0.08;
            const double GAMMA = 0.10;
            const double MU = 0.005;
            const double INFECTADOS_INICIALES = 0.001; 

            Console.WriteLine("=== 1. VALIDACIÓN CASO PEQUEÑO (10x10, 10 días) ===");
            var simPequena = new SimuladorSIRSecuencial(10, 10, BETA, GAMMA, MU, SEED);
            simPequena.InicializarPoblacion(0.05);
            simPequena.EjecutarSimulacion(10, "../Resultados/validacion_10x10.csv", imprimirGrilla: true);

            Console.WriteLine("=== 2. SIMULACIÓN COMPLETA SECUENCIAL (1000x1000, 365 días) ===");

            var warmup = new SimuladorSIRSecuencial(200, 200, BETA, GAMMA, MU, SEED);
            warmup.InicializarPoblacion(INFECTADOS_INICIALES);
            warmup.EjecutarSimulacion(10, "../Resultados/warmup_tmp.csv");
            if (File.Exists("../Resultados/warmup_tmp.csv")) File.Delete("../Resultados/warmup_tmp.csv");

            const int REPETICIONES = 3;
            double sumaMs = 0;
            for (int rep = 0; rep < REPETICIONES; rep++)
            {
                var simGrande = new SimuladorSIRSecuencial(1000, 1000, BETA, GAMMA, MU, SEED);
                simGrande.InicializarPoblacion(INFECTADOS_INICIALES);

                var sw = Stopwatch.StartNew();
                simGrande.EjecutarSimulacion(365, "../Resultados/estadisticas_secuencial.csv", rutaCarpetaFrames: null);
                sw.Stop();
                sumaMs += sw.Elapsed.TotalMilliseconds;
            }

            double tiempoSecuencialPuroMs = sumaMs / REPETICIONES;
            File.WriteAllText("../Resultados/tiempo_secuencial.txt",
                tiempoSecuencialPuroMs.ToString("F4", CultureInfo.InvariantCulture));

            var lineas = File.ReadAllLines("../Resultados/estadisticas_secuencial.csv");
            var dia1 = lineas[2].Split(','); 
            var dia365 = lineas[^1].Split(',');
            double r0Teorico = (8.0 * BETA) / (GAMMA + MU);

            Console.WriteLine($"Tiempo secuencial puro (promedio {REPETICIONES} corridas, sin frames): {tiempoSecuencialPuroMs:F2} ms ({tiempoSecuencialPuroMs / 1000.0:F3} s)");
            Console.WriteLine($"R0 Teórico (vecindad Moore 8 vecinos): {r0Teorico:F2}");
            Console.WriteLine($"R0 Estimado Empírico (Día 1, S ≈ N):   {dia1[7]}");
            Console.WriteLine($"Resumen Día 365 -> Contagiados acumulados: {dia365[6]} | Fallecidos: {dia365[4]}");
        }
    }
}