-- Notas de crédito y débito: se aplican solas a la factura que corrigen (CodRef 1 anula, 2 corrige texto,
-- 3 corrige montos). Cada nota recibida guarda la clave del documento que referencia para encontrar el grupo.
-- Es idempotente: se puede ejecutar más de una vez. En una base existente:
--   docker exec -i pg-huella psql -U postgres -d huella < db/22_notas_credito_debito.sql
-- (./iniciar.sh también la aplica en cada arranque.)

ALTER TABLE entrega_documento ADD COLUMN IF NOT EXISTS referencia_clave TEXT;   -- RUT emisor/tipo/folio referido
CREATE INDEX IF NOT EXISTS ix_entrega_documento_referencia ON entrega_documento (referencia_clave)
    WHERE referencia_clave IS NOT NULL;

-- Las notas que antes quedaban «por asignar» para ajuste manual vuelven a la cola para aplicarse solas.
UPDATE entrega_documento SET estado = 'pendiente', motivos = '[]', resultado = NULL
WHERE estado = 'por_asignar'
  AND (motivos @> '[{"codigo": "nota_credito"}]' OR motivos @> '[{"codigo": "nota_debito"}]');
