-- =====================================================================================
-- Seguridad_RLS.sql  ·  OWASP A01 (control de acceso) en Supabase
--
-- Supabase publica automáticamente una API REST (PostgREST) para cada tabla del esquema
-- "public", a la que se entra con los roles "anon" y "authenticated" usando la clave
-- pública del proyecto. Eventia NO usa esa API: el frontend solo habla con la API .NET,
-- que se conecta como "postgres" (dueño de las tablas) y por eso RLS no la afecta.
--
-- Este script:
--   1) activa Row Level Security en TODAS las tablas de "public" (sin políticas = nadie
--      entra por la API REST de Supabase);
--   2) quita los permisos directos de anon/authenticated sobre tablas, secuencias y funciones;
--   3) evita que las tablas que se creen después vuelvan a quedar abiertas.
--
-- Se puede ejecutar varias veces sin problema. Ejecutar en Supabase → SQL Editor.
-- =====================================================================================

-- 1) RLS en todas las tablas
DO $$
DECLARE t record;
BEGIN
  FOR t IN SELECT tablename FROM pg_tables WHERE schemaname = 'public' LOOP
    EXECUTE format('ALTER TABLE public.%I ENABLE ROW LEVEL SECURITY', t.tablename);
  END LOOP;
END $$;

-- 2) y 3) Sin permisos para los roles de la API REST (solo existen en Supabase)
DO $$
BEGIN
  IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'anon') THEN
    EXECUTE 'REVOKE ALL ON ALL TABLES IN SCHEMA public FROM anon, authenticated';
    EXECUTE 'REVOKE ALL ON ALL SEQUENCES IN SCHEMA public FROM anon, authenticated';
    EXECUTE 'REVOKE EXECUTE ON ALL FUNCTIONS IN SCHEMA public FROM anon, authenticated';
    EXECUTE 'ALTER DEFAULT PRIVILEGES IN SCHEMA public REVOKE ALL ON TABLES FROM anon, authenticated';
    EXECUTE 'ALTER DEFAULT PRIVILEGES IN SCHEMA public REVOKE ALL ON SEQUENCES FROM anon, authenticated';
    EXECUTE 'ALTER DEFAULT PRIVILEGES IN SCHEMA public REVOKE EXECUTE ON FUNCTIONS FROM anon, authenticated';
  END IF;
END $$;

-- Comprobación: todas las tablas deben salir con rls_activo = true
SELECT tablename AS tabla, rowsecurity AS rls_activo
FROM pg_tables
WHERE schemaname = 'public'
ORDER BY tablename;

-- Si después de ejecutarlo la API .NET dejara de leer datos (no debería, porque se conecta
-- como dueño de las tablas), se revierte el paso 1 con:
--   DO $$ DECLARE t record; BEGIN FOR t IN SELECT tablename FROM pg_tables WHERE schemaname='public'
--   LOOP EXECUTE format('ALTER TABLE public.%I DISABLE ROW LEVEL SECURITY', t.tablename); END LOOP; END $$;
