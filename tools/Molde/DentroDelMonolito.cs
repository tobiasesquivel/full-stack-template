using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Runtime;
using System.Runtime.Loader;
using System.Text.Json;

namespace Molde;

public static class DentroDelMonolito
{
    private const string DisenoDeEf = "Microsoft.EntityFrameworkCore.Design";

    public static int Atender(string carpeta, string perfil)
    {
        int codigo = 1;
        try
        {
            string ensamblados = Path.Combine(carpeta, $"{perfil}.ensamblados");
            bool conocido = File.Exists(Path.Combine(carpeta, $"{perfil}.perfil"));
            ProfileOptimization.SetProfileRoot(carpeta);
            ProfileOptimization.StartProfile($"{perfil}.perfil");
            Precargar(ensamblados);
            if (Console.In.ReadLine() is { Length: > 0 } archivo)
            {
                Generar(JsonSerializer.Deserialize<PedidoAlMotor>(File.ReadAllText(archivo))!, ensamblados);
                codigo = 0;
            }

            if (!conocido)
                ProfileOptimization.StartProfile(null);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error is TargetInvocationException { InnerException: { } causa } ? causa : error);
        }

        Console.Out.Flush();
        Console.Error.Flush();
        Environment.Exit(codigo);
        return codigo;
    }

    private static void Generar(PedidoAlMotor pedido, string ensamblados)
    {
        var jasper = Assembly.Load("JasperFx");
        Type generador = Tipo(jasper, "JasperFx.CodeGeneration.DynamicCodeBuilder");
        generador.GetProperty("WithinCodegenCommand")!.SetValue(null, true);
        IServiceProvider servicios = LevantarSinArrancar(Cargar(pedido));
        List<string> migrados = pedido.Migraciones.Count > 0 ? Migrar(pedido) : [];
        GenerarWolverine(jasper, generador, servicios, pedido);
        File.WriteAllText(pedido.Respuesta, JsonSerializer.Serialize(migrados));
        File.WriteAllLines(ensamblados, AppDomain.CurrentDomain.GetAssemblies()
            .Where(ensamblado => !ensamblado.IsDynamic)
            .Select(ensamblado => ensamblado.GetName().Name!)
            .Where(nombre => nombre != pedido.Ensamblado && !nombre.StartsWith($"{pedido.Ensamblado}.", StringComparison.Ordinal)));
    }

    private static Assembly Cargar(PedidoAlMotor pedido)
    {
        using var biblioteca = new MemoryStream(File.ReadAllBytes(pedido.Biblioteca));
        return AssemblyLoadContext.Default.LoadFromStream(biblioteca);
    }

    private static void Precargar(string ensamblados)
    {
        if (!File.Exists(ensamblados))
            return;

        foreach (string nombre in File.ReadLines(ensamblados))
        {
            try
            {
                Assembly.Load(nombre);
            }
            catch (Exception error) when (error is IOException or BadImageFormatException)
            {
            }
        }
    }

    private static List<string> Migrar(PedidoAlMotor pedido)
    {
        var ef = Assembly.Load(DisenoDeEf);
        Action<string> escribir = Console.Error.WriteLine;
        Action<string> callar = _ => { };
        object informes = Activator.CreateInstance(Tipo(ef, $"{DisenoDeEf}.OperationReportHandler"), escribir, escribir, callar, callar)!;
        Type ejecutor = Tipo(ef, $"{DisenoDeEf}.OperationExecutor");
        object operaciones = Activator.CreateInstance(ejecutor, informes, new Hashtable
        {
            ["targetName"] = pedido.Ensamblado,
            ["startupTargetName"] = pedido.Ensamblado,
            ["projectDir"] = pedido.Carpeta,
            ["rootNamespace"] = pedido.Espacio,
            ["language"] = "C#",
            ["nullable"] = true,
            ["toolsVersion"] = null,
            ["remainingArguments"] = Array.Empty<string>(),
        })!;

        List<string> migrados = [];
        foreach (PedidoDeMigracion migracion in pedido.Migraciones)
        {
            if (!migracion.Inicial)
            {
                (string? tipo, string? mensaje) = Operar(ef, ejecutor, operaciones, "HasPendingModelChanges", new Hashtable { ["contextType"] = migracion.Contexto });
                if (tipo is null)
                    continue;

                if (mensaje is null || !mensaje.Contains("Changes have been made", StringComparison.Ordinal))
                    throw new MoldeException($"EF no pudo comparar el modelo de {migracion.Contexto} con su última migración: {mensaje}");
            }

            (string? falla, string? detalle) = Operar(ef, ejecutor, operaciones, "AddMigration", new Hashtable
            {
                ["name"] = migracion.Nombre,
                ["outputDir"] = migracion.Destino,
                ["contextType"] = migracion.Contexto,
                ["namespace"] = migracion.Espacio,
                ["dryRun"] = false,
            });
            if (falla is not null)
                throw new MoldeException($"EF no pudo crear la migración {migracion.Nombre} de {migracion.Contexto}: {detalle}");

            migrados.Add(migracion.Contexto);
        }

        return migrados;
    }

    private static (string? Tipo, string? Mensaje) Operar(Assembly ef, Type ejecutor, object operaciones, string operacion, Hashtable argumentos)
    {
        Type respuesta = Tipo(ef, $"{DisenoDeEf}.OperationResultHandler");
        object resultado = Activator.CreateInstance(respuesta)!;
        Type pedida = ejecutor.GetNestedType(operacion) ?? throw new MoldeException($"EF no trae la operación {operacion}: cambió de versión y hay que ajustar Motor.cs");
        Activator.CreateInstance(pedida, operaciones, resultado, argumentos);
        return ((string?)respuesta.GetProperty("ErrorType")!.GetValue(resultado), (string?)respuesta.GetProperty("ErrorMessage")!.GetValue(resultado));
    }

    private static void GenerarWolverine(Assembly jasper, Type generador, IServiceProvider servicios, PedidoAlMotor pedido)
    {
        Type coleccion = Tipo(jasper, "JasperFx.CodeGeneration.ICodeFileCollection");
        object[] encontradas = [.. ((IEnumerable)servicios.GetService(typeof(IEnumerable<>).MakeGenericType(coleccion))!).Cast<object>()];
        if (encontradas.Length == 0)
            throw new MoldeException("el monolito no registra código de Wolverine para generar");

        foreach (object reglas in encontradas.Select(encontrada => coleccion.GetProperty("Rules")!.GetValue(encontrada)!).Distinct(ReferenceEqualityComparer.Instance))
        {
            PropertyInfo salida = reglas.GetType().GetProperty("GeneratedCodeOutputPath")!;
            string relativa = Path.GetRelativePath(pedido.Carpeta, Path.GetFullPath((string)salida.GetValue(reglas)!, pedido.Carpeta));
            salida.SetValue(reglas, Path.Combine(pedido.Generado, relativa));
        }

        var colecciones = Array.CreateInstance(coleccion, encontradas.Length);
        encontradas.CopyTo(colecciones, 0);
        object generacion = Activator.CreateInstance(generador, servicios, colecciones)!;
        generador.GetProperty("ServiceVariableSource")!.SetValue(generacion, servicios.GetService(Tipo(jasper, "JasperFx.CodeGeneration.Model.IServiceVariableSource")));
        generador.GetMethod("WriteGeneratedCode")!.Invoke(generacion, [(Action<string>)(_ => { })]);
    }

    private static IServiceProvider LevantarSinArrancar(Assembly aplicacion)
    {
        object? host = null;
        using IDisposable escucha = DiagnosticListener.AllListeners.Subscribe(new Observador<DiagnosticListener>(fuente =>
        {
            if (fuente.Name != "Microsoft.Extensions.Hosting")
                return;

            fuente.Subscribe(new Observador<KeyValuePair<string, object?>>(evento =>
            {
                if (evento.Key != "HostBuilt" || host is not null)
                    return;

                host = evento.Value;
                throw (Exception)Activator.CreateInstance(Tipo(Assembly.Load("Microsoft.Extensions.Hosting.Abstractions"), "Microsoft.Extensions.Hosting.HostAbortedException"))!;
            }));
        }));

        MethodInfo entrada = aplicacion.EntryPoint ?? throw new MoldeException($"{aplicacion.GetName().Name} no tiene punto de entrada");
        try
        {
            entrada.Invoke(null, entrada.GetParameters().Length == 0 ? [] : [Array.Empty<string>()]);
        }
        catch (TargetInvocationException) when (host is not null)
        {
        }

        return host is null
            ? throw new MoldeException($"{aplicacion.GetName().Name} terminó sin construir su host: el error está arriba")
            : (IServiceProvider)host.GetType().GetProperty("Services")!.GetValue(host)!;
    }

    private static Type Tipo(Assembly ensamblado, string nombre) =>
        ensamblado.GetType(nombre) ?? throw new MoldeException($"{ensamblado.GetName().Name} {ensamblado.GetName().Version} no trae {nombre}: cambió de versión y hay que ajustar Motor.cs");

    private sealed class Observador<T>(Action<T> alRecibir) : IObserver<T>
    {
        public void OnNext(T value) => alRecibir(value);

        public void OnError(Exception error)
        {
        }

        public void OnCompleted()
        {
        }
    }
}
