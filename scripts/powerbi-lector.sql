-- Usuario de SOLO LECTURA para Power BI o Excel («Obtener datos»), con acceso únicamente a las vistas del esquema reportes.
-- No ve las tablas (ni contraseñas, RUT o correos) y no puede insertar, modificar ni borrar nada.
--
-- Cómo usarlo (lo hace el administrador, una sola vez):
--   1. Portal de Azure → base de datos EnamiEvaluacion → «Editor de consultas» → inicie sesión como administrador.
--   2. Pegue este script, reemplace ESCRIBA-AQUI-UNA-CLAVE por una clave nueva y larga (no la deje en ningún archivo) y ejecútelo.
--   3. Entregue la clave a quien hará los análisis por un canal seguro (no por correo ni chat).
-- Las vistas las crea la aplicación al iniciar; si aún no existen, reinicie la aplicación web una vez.

IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'lector_reportes')
    CREATE USER lector_reportes WITH PASSWORD = N'ESCRIBA-AQUI-UNA-CLAVE';
GO
GRANT SELECT ON SCHEMA::reportes TO lector_reportes;
DENY SELECT ON SCHEMA::dbo TO lector_reportes;
GO

-- Comprobación: debe listar solo las 4 vistas
EXECUTE AS USER = N'lector_reportes';
SELECT TABLE_SCHEMA, TABLE_NAME FROM INFORMATION_SCHEMA.TABLES ORDER BY 1, 2;
REVERT;

-- Para quitar el acceso más adelante:
--   DROP USER lector_reportes;
