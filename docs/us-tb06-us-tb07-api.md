# US-TB06 y US-TB07 · Conflictos de extracción y sustento de correcciones

QuotationIntake conserva la evidencia de los valores que se revisan. Una cotización solo ingresa al flujo de simulación tras pasar por la confirmación existente. Los endpoints mantienen la autorización de compras del módulo.

## US-TB06 · Elegir un candidato

`POST /api/v1/quotations/{quotationId}/process` y `GET /api/v1/quotations/{quotationId}` devuelven por campo:

- `hasPendingConflict` indica si el analista debe seleccionar un candidato.
- `candidates` contiene identificadores, valores y evidencia de origen. Valores equivalentes como `4.20` y `4.200` se agrupan como un candidato.
- `selectedCandidateId` conserva la elección junto con las alternativas. Mientras exista un conflicto, el campo está `Unresolved` y su valor actual es nulo.

El extractor remite candidatos por el mismo campo de la misma línea. El backend verifica que su valor y su referencia estén en el texto del PDF registrado. Las referencias que no se pueden comprobar no se convierten en candidatos. Un campo obligatorio sin evidencia válida queda pendiente de revisión con el proveedor OpenAI. El proveedor Stub mantiene su uso sintético para desarrollo.

Elegir con `POST /api/v1/quotations/{quotationId}/fields/{fieldId}/conflict-resolution`:

```json
{
  "candidateId": "UUID_DEL_CANDIDATO",
  "reason": "La página 2 contiene el precio de la revisión firmada.",
  "expectedVersion": 3
}
```

La respuesta es `204`. Recargar el detalle antes de confirmar. Se conserva el ID elegido, los valores descartados y el historial con autor, fecha, motivo y evidencia. La edición genérica no sustituye la selección de un campo en conflicto.

## US-TB07 · Anclar una corrección a su PDF

1. Consultar `GET /api/v1/quotations/{quotationId}/document/pages/{pageNumber}` con página desde 1. Devuelve `documentSha256`, `pageNumber`, `pageCount` y el texto normalizado de esa página. `pageCount` indica el total de páginas del PDF.
2. Conservar el fragmento seleccionado y, si se repite, su `offset`. El desplazamiento se mide en unidades UTF‑16 desde cero sobre el campo `text` devuelto por la API.
3. Enviar `PUT /api/v1/quotations/{quotationId}/fields/{fieldId}` con el valor corregido y `evidence`:

```json
{
  "value": "4.25",
  "reason": "Precio confirmado en el PDF.",
  "expectedVersion": 3,
  "evidence": {
    "documentSha256": "HASH_DEVUELTO_POR_LA_API",
    "pageNumber": 2,
    "fragment": "Unit price PEN 4.25"
  }
}
```

Se responde `204` si el sustento corresponde al documento guardado. Si el archivo no coincide, falta la página, el fragmento no se encuentra o hay varias coincidencias sin offset, responde `422 unprocessable_document` y no aplica la corrección. Ante una versión de cotización desactualizada responde `409`.

El detalle de la corrección incluye `evidence` con la página, el fragmento, el hash y el desplazamiento verificados. Para mantener los clientes actuales, las correcciones ordinarias sin conflicto pueden seguir enviándose sin `evidence`. Esas correcciones se conservan sin ancla y no acreditan verificación documental. El anclaje usa la capa de texto del PDF, por lo que un escaneo sin texto verificable no admite esta operación.

## Migración y pruebas

Aplicar `AddQuotationConflictEvidence` en `QuotationIntakeDbContext`. Añade candidatos y elección a los campos, evidencia a las correcciones y un índice de evidencia por especificación extraída. Las columnas nuevas son anulables para las filas antiguas.

- Dominio: `QuotationEvidenceTests.cs`.
- Integración con PDF real, extracción controlada y PostgreSQL: `QuotationEvidenceAcceptanceTests.cs`.
- Gherkin ejecutable: `QuotationReviewEvidence.feature`.

```powershell
pwsh -NoProfile -File tests/run-tests.ps1 -Story US-TB06 -Level All
pwsh -NoProfile -File tests/run-tests.ps1 -Story US-TB07 -Level All
```
