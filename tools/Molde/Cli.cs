using System.Diagnostics;

namespace Molde;

public static class Cli
{
    public const string Uso = """
        Uso: node tools/molde.mjs <comando> [opciones]

          inicializar
              Una sola vez, después de `dotnet new fst`: rehace las migraciones de cada contexto sin la historia
              del template, corre `codegen write`, hace `git init -b main` y el primer commit con el sha de fst.json.
          feature <Feature> [--con-dueño [--entidad <Entidad>]]
              backend/Features/<Feature>/ con su <Feature>Feature y su DbContext. Con --con-dueño suma la entidad
              con dueño, sus permisos y su participación en el cierre de cuenta. Sin Contracts/.
          comando <Slice> --feature <Feature> [--ruta /<ruta>] [--alta | --por-id | --edicion] [--permiso <Permiso>] [--entidad <Entidad>]
              Slice que escribe: comando, handler, validador, endpoint POST, request y test.
              --alta: da de alta la entidad con dueño de la feature y antes pide el permiso Create. Responde 201
              con su id y su versión, que arranca en 1.
              --edicion: PUT /{id}<ruta>; carga la entidad como --por-id, compara la versión que manda el cliente
              (409 si quedó vieja), llama a su transición Update, que sube la versión, y responde la nueva.
              --por-id: POST /{id}/<ruta>; carga la entidad (404 si no existe) y deja pasar al dueño o a quien
              tenga el permiso (403 si no): Update si no pasás --permiso. Sus tests cubren 403, 404 y el rol con el permiso.
          query <Slice> --feature <Feature> [--ruta /<ruta>] [--por-id [--permiso <Permiso>] | --listado] [--entidad <Entidad>]
              Slice que lee: query, handler, validador, endpoint GET, response y test.
              --por-id: GET /{id}, proyecta la entidad con su dueño y chequea dueño o permiso: Read si no pasás --permiso.
              --listado: GET de la feature con las entidades de quien llama, de la más nueva a la más vieja, paginadas
              por keyset (cursor y pageSize, responde { items, nextCursor }) y proyectadas sin rastrear. No pide permiso.
          evento <Evento> --feature <Feature>
              Evento de dominio guardado en el outbox de la feature, con su nombre en MessageNames/.
          contract <Evento> --feature <Feature> --para <Otra> [--slice <Slice>]
              Publica el evento como <Evento>Info en Contracts/ y genera en <Otra> el consumidor que lo pide.
          consumidor <Slice> --feature <Feature> (--contract <Origen>.<Evento> | --de <Proceso> --evento <Evento>)
              Slice que consume, con inbox: el contrato de otra feature o el evento de otro proceso.

        Cada pieza registra lo suyo en <Feature>Feature.cs, compila el monolito y los tests, crea la migración si el modelo
        cambió y corre `codegen write`. --alta, --por-id y --edicion crean la entidad con <Entidad>.Create(ownerId, now).
        Varias piezas separadas por `+` se escriben en orden y compilan, migran y regeneran una sola vez:
          feature Pagos --con-dueño + comando CrearPago --feature Pagos --alta + query GetPago --feature Pagos --por-id
        No genera sagas ni procesos propios: Auth y Users son el ejemplo vivo.
        """;

    public static int Ejecutar(IReadOnlyList<string> args, string carpeta, TextWriter salida, TextWriter errores)
    {
        if (args.Count == 0 || args[0] is "-h" or "--help" or "ayuda")
        {
            salida.WriteLine(Uso);
            return args.Count == 0 ? 1 : 0;
        }

        if (args[0] == Motor.Comando && args.Count == 3)
            return DentroDelMonolito.Atender(args[1], args[2]);

        try
        {
            List<Argumentos> piezas = [.. Piezas(args).Select(Argumentos.Leer)];
            Proyecto proyecto = Proyecto.Encontrar(carpeta);
            using FileStream turno = TomarTurno(proyecto);
            var procesos = new Procesos(salida);
            if (piezas[0].Comando == "inicializar")
            {
                if (piezas.Count > 1)
                    throw new MoldeException("inicializar va solo, sin otras piezas");

                Inicializar.Ejecutar(proyecto, piezas[0], procesos, salida);
                return 0;
            }

            var resultados = new List<Resultado>();
            var respaldo = new Respaldo(proyecto);
            try
            {
                foreach (Argumentos pieza in piezas)
                {
                    Resultado resultado = Planear(proyecto, pieza);
                    resultados.Add(resultado);
                    resultado.Plan.Escribir(salida);
                }

                Terminar(resultados, procesos, respaldo, proyecto, salida);
            }
            catch (Exception error) when (resultados.Count > 0)
            {
                IReadOnlyList<string> sinVolver = respaldo.Restaurar();
                List<string> tocados = [.. resultados.AsEnumerable().Reverse().SelectMany(resultado => resultado.Plan.Deshacer())];
                string aviso = tocados.Count == 0
                    ? string.Empty
                    : $"; no toqué {string.Join(", ", tocados.Select(proyecto.Relativa))}, que cambiaron mientras corría el molde";
                if (sinVolver.Count > 0)
                    aviso += $"; no pude devolver {string.Join(", ", sinVolver.Select(proyecto.Relativa))} (¿abiertos por otro programa?): revisalos con git";
                throw new MoldeException($"{error.Message}\nel molde deshizo lo que escribió (sus archivos y, si llegó a correrlas, la migración de la pieza y el código generado de Wolverine){aviso}; el error del compilador está arriba");
            }
            foreach (string aviso in resultados.SelectMany(resultado => resultado.Avisos))
                salida.WriteLine(aviso);

            return 0;
        }
        catch (MoldeException error)
        {
            errores.WriteLine($"molde: {error.Message}");
            return 1;
        }
    }

    public static Resultado Planear(Proyecto proyecto, Argumentos argumentos) => argumentos.Comando switch
    {
        "feature" => PiezaFeature.Planear(proyecto, argumentos),
        "comando" => PiezaSlice.Planear(proyecto, argumentos, esQuery: false),
        "query" => PiezaSlice.Planear(proyecto, argumentos, esQuery: true),
        "evento" => PiezaEvento.Planear(proyecto, argumentos),
        "contract" => PiezaContract.Planear(proyecto, argumentos),
        "consumidor" => PiezaConsumidor.Planear(proyecto, argumentos),
        _ => throw new MoldeException($"no conozco el comando '{argumentos.Comando}'\n{Uso}"),
    };

    private static FileStream TomarTurno(Proyecto proyecto)
    {
        string archivo = Path.Combine(Directory.CreateDirectory(Path.Combine(proyecto.Backend, "obj")).FullName, "molde.turno");
        try
        {
            return new FileStream(archivo, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            throw new MoldeException("ya hay otro molde corriendo en este proyecto: esperá a que termine, o encadená las piezas con `+`");
        }
    }

    private static IEnumerable<IReadOnlyList<string>> Piezas(IReadOnlyList<string> args)
    {
        var pieza = new List<string>();
        foreach (string arg in args)
        {
            if (arg != "+")
            {
                pieza.Add(arg);
                continue;
            }

            if (pieza.Count == 0)
                throw new MoldeException("hay un `+` sin pieza antes");

            yield return pieza;
            pieza = [];
        }

        if (pieza.Count == 0)
            throw new MoldeException("hay un `+` sin pieza después");

        yield return pieza;
    }

    private static void Terminar(IReadOnlyList<Resultado> resultados, Procesos procesos, Respaldo respaldo, Proyecto proyecto, TextWriter salida)
    {
        var reloj = Stopwatch.StartNew();
        void Contar(string hecho)
        {
            salida.WriteLine($"{hecho} ({reloj.Elapsed.TotalSeconds:0.0} s)");
            reloj.Restart();
        }

        var compilador = Compilador.Preparar(proyecto, procesos);
        Contar("preparada la compilación");
        using var motor = Motor.Arrancar(proyecto, procesos, compilador, migra: resultados.Any(resultado => resultado.Migraciones.Any()));
        List<PedidoDeMigracion> pedidas = [];
        foreach (Migracion migracion in resultados.SelectMany(resultado => resultado.Migraciones).DistinctBy(migracion => migracion.Feature))
        {
            string contexto = $"{migracion.Feature}DbContext";
            string carpeta = Path.Combine(proyecto.Feature(migracion.Feature), "Persistence", "Migrations");
            pedidas.Add(new PedidoDeMigracion(
                contexto,
                migracion.Nombre,
                migracion.Inicial,
                Path.GetRelativePath(proyecto.CarpetaDelMonolito, carpeta),
                $"{proyecto.Nombre}.Features.{migracion.Feature}.Persistence.Migrations"));
        }

        if (pedidas.Count == 0)
            compilador.CompilarMonolito();
        else
            compilador.CompilarMonolitoSinAnalizar();

        Contar("compilado el monolito");
        foreach (PedidoDeMigracion pedida in pedidas)
            respaldo.AntesDeMigrar(Path.GetFullPath(Path.Combine(proyecto.CarpetaDelMonolito, pedida.Destino)), pedida.Nombre, pedida.Contexto);

        var pruebas = Task.Run(compilador.CompilarPruebas);
        IReadOnlyList<string> migrados;
        try
        {
            migrados = motor.Correr(pedidas);
        }
        finally
        {
            Task.WaitAny(pruebas);
        }

        pruebas.GetAwaiter().GetResult();
        var dotnet = new Dotnet(proyecto, procesos);
        foreach (PedidoDeMigracion migrada in pedidas.Where(pedida => migrados.Contains(pedida.Contexto)))
        {
            string carpeta = Path.GetFullPath(Path.Combine(proyecto.CarpetaDelMonolito, migrada.Destino));
            respaldo.AntesDeMoverSnapshot(carpeta, migrada.Contexto);
            dotnet.MoverSnapshot(migrada.Contexto, carpeta, proyecto.CarpetaDelMonolito);
        }

        respaldo.AntesDeRegenerarWolverine();
        motor.GuardarWolverine();
        Contar("compilados los tests y regenerado el código de Wolverine");
        if (pedidas.Count == 0)
            return;

        compilador.CompilarMonolito();
        Contar(migrados.Count == 0 ? "revisado el monolito: el modelo no cambió" : $"creada y compilada la migración de {string.Join(", ", migrados)}");
    }
}
