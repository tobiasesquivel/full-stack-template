using System.Diagnostics;
using System.Text;

namespace Molde;

public sealed class Procesos
{
    private static readonly IReadOnlyDictionary<string, string> DisenoSinServicios = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ConnectionStrings__DefaultConnection"] = "Host=localhost;Database=codegen;Username=codegen;Password=codegen",
        ["Messaging__RabbitMqUri"] = "amqp://localhost:5672/",
    };

    private readonly TextWriter _salida;

    public Procesos(TextWriter salida)
    {
        _salida = salida;
    }

    public void Correr(string carpeta, string archivo, params string[] argumentos)
    {
        _salida.WriteLine($"> {archivo} {string.Join(' ', argumentos)}");
        using Process proceso = Process.Start(Preparar(carpeta, archivo, argumentos, redirigir: false))
            ?? throw new MoldeException($"no pude arrancar {archivo}");
        proceso.WaitForExit();
        if (proceso.ExitCode != 0)
            throw new MoldeException($"`{archivo} {string.Join(' ', argumentos)}` terminó con {proceso.ExitCode}");
    }

    public (int Codigo, string Salida) Capturar(string carpeta, string archivo, params string[] argumentos)
    {
        _salida.WriteLine($"> {archivo} {string.Join(' ', argumentos)}");
        return Capturar(carpeta, null, archivo, argumentos);
    }

    public (int Codigo, string Salida) Capturar(string carpeta, IReadOnlyDictionary<string, string>? entorno, string archivo, params string[] argumentos)
    {
        using Process proceso = Arrancar(carpeta, entorno, archivo, argumentos);
        Task<string> salida = proceso.StandardOutput.ReadToEndAsync();
        Task<string> errores = proceso.StandardError.ReadToEndAsync();
        proceso.WaitForExit();
        return (proceso.ExitCode, salida.GetAwaiter().GetResult() + errores.GetAwaiter().GetResult());
    }

    public Process Arrancar(string carpeta, IReadOnlyDictionary<string, string>? entorno, string archivo, params string[] argumentos)
    {
        ProcessStartInfo inicio = Preparar(carpeta, archivo, argumentos, redirigir: true);
        foreach ((string clave, string valor) in entorno ?? new Dictionary<string, string>(StringComparer.Ordinal))
            inicio.Environment[clave] = valor;

        return Process.Start(inicio) ?? throw new MoldeException($"no pude arrancar {archivo}");
    }

    private static ProcessStartInfo Preparar(string carpeta, string archivo, string[] argumentos, bool redirigir)
    {
        var inicio = new ProcessStartInfo(archivo)
        {
            WorkingDirectory = carpeta,
            UseShellExecute = false,
            RedirectStandardInput = redirigir,
            RedirectStandardOutput = redirigir,
            RedirectStandardError = redirigir,
        };
        if (redirigir)
        {
            inicio.StandardOutputEncoding = Encoding.UTF8;
            inicio.StandardErrorEncoding = Encoding.UTF8;
        }

        foreach (string argumento in argumentos)
            inicio.ArgumentList.Add(argumento);

        foreach ((string clave, string valor) in DisenoSinServicios)
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(clave)))
                inicio.Environment[clave] = valor;
        }

        return inicio;
    }
}
