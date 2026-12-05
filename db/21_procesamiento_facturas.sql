-- Procesamiento automático: cada documento recibido (entrega_documento) se convierte en registros de actividad
-- según las reglas de facturas, se calcula y se audita con la conexión como autor. Lo que no se puede registrar
-- queda «por asignar» o «rechazado» con el motivo. Módulo procesamiento-automatico de MAPA-facturas-automaticas.md.
-- Es idempotente: se puede ejecutar más de una vez. En una base existente:
--   docker exec -i pg-huella psql -U postgres -d huella < db/21_procesamiento_facturas.sql
-- (./iniciar.sh también la aplica en cada arranque.)

-- Estados de entrega_documento: pendiente → procesado | por_asignar | rechazado | reemplazado (llegó una versión
-- más nueva del mismo documento antes de procesarlo).
ALTER TABLE entrega_documento ADD COLUMN IF NOT EXISTS motivos JSONB NOT NULL DEFAULT '[]';
ALTER TABLE entrega_documento ADD COLUMN IF NOT EXISTS procesado_en TIMESTAMPTZ;
ALTER TABLE entrega_documento ADD COLUMN IF NOT EXISTS resultado TEXT;      -- «2 registros creados», «sin cambios»…
CREATE INDEX IF NOT EXISTS ix_entrega_documento_estado ON entrega_documento (estado) WHERE estado = 'pendiente';

-- De qué documento recibido salió el registro (trazabilidad y para actualizarlo si la factura cambia).
ALTER TABLE registro_actividad ADD COLUMN IF NOT EXISTS entrega_documento_id BIGINT REFERENCES entrega_documento(id);
CREATE INDEX IF NOT EXISTS ix_registro_entrega_documento ON registro_actividad (entrega_documento_id)
    WHERE entrega_documento_id IS NOT NULL;
