# US-TB01 y US-TB05 · Propuestas técnicas y traspasos

Ambos flujos pertenecen a SupplyRequests. Se utilizan los roles actuales de SmartQuote y las versiones devueltas por la API.

## US-TB01 · Propuesta de corrección técnica

El especialista destinatario puede proponer un cambio sobre una aclaración abierta. La propuesta conserva el valor vigente y el propuesto, el motivo, el autor y la revisión técnica base. Solo un jefe de adquisiciones activo puede decidir. Aceptar aplica una revisión y deja sin vigencia las simulaciones anteriores. Rechazar registra el motivo y conserva el requisito. Las simulaciones obsoletas siguen disponibles para consulta histórica.

| Operación | Acceso y respuesta |
| --- | --- |
| `POST /api/v1/technical-clarifications/{id}/requirement-proposals` | Especialista destinatario activo. `201` con la propuesta `Pending`. |
| `GET /api/v1/technical-clarifications/{id}/requirement-proposals?page=1&pageSize=20` | Especialista destinatario, analista o jefe activo. `200` con las propuestas y sus decisiones. |
| `POST /api/v1/technical-clarifications/{id}/requirement-proposals/{proposalId}/decision` | Jefe activo. `200` con el resultado `Accepted` o `Rejected`. |
| `GET /api/v1/purchase-requests/{requestId}/requirement-revisions` | Consulta del historial técnico que ya existe. Devuelve las revisiones aplicadas. |

Ejemplo de propuesta. Si se omite `operator`, `expectedValue` o `unitOfMeasure`, se conserva el atributo vigente. Debe cambiar al menos uno.

```json
{
  "expectedValue": "21",
  "reason": "El especialista confirmó el mínimo de proteína para el lote.",
  "expectedClarificationVersion": 1,
  "expectedRequestVersion": 3
}
```

Ejemplo de decisión. Usar la versión devuelta al consultar la propuesta.

```json
{
  "decision": "Accept",
  "reason": "Se verificó la especificación del insumo solicitado.",
  "expectedVersion": 1
}
```

- Existe como máximo una propuesta pendiente por requisito de la solicitud.
- Si otra revisión cambió la especificación, aceptar devuelve `409 technical_proposal_outdated` con `baseTechnicalRevision` y `currentTechnicalRevision`. El jefe puede rechazar esa propuesta y el especialista puede presentar otra con la revisión vigente.
- La escritura directa anterior `POST .../requirement-revisions` devuelve `410 Gone`. Los clientes que la usaban deben pasar a propuesta y decisión. El registro de aclaraciones, sus respuestas y la consulta del historial siguen disponibles.

## US-TB05 · Retomar una solicitud reasignada

`PUT /api/v1/purchase-requests/{requestId}/assignment` conserva `analystId`, `reason` y `expectedVersion`. Cuando cambia el analista, el jefe debe enviar también `nextStep` (hasta 500 caracteres) y `contextNote` (hasta 2000). La asignación inicial conserva su contrato y puede omitirlos.

```json
{
  "analystId": "ID_DEL_NUEVO_ANALISTA",
  "reason": "Redistribución de carga",
  "nextStep": "Comparar las ofertas ya verificadas",
  "contextNote": "Priorizar la revisión del plazo de entrega.",
  "expectedVersion": 4
}
```

El detalle de la solicitud incluye `currentHandoff` para el jefe y el analista actualmente asignado. Contiene el responsable anterior, el nuevo, el actor, la fecha, el siguiente paso, la nota y enlaces a registros relacionados. Los enlaces reutilizan los permisos de historial, revisiones, cotizaciones y simulaciones. Para otros roles, `currentHandoff` es nulo. El historial de asignaciones permanece consultable por personal de compras, pero la nota y el siguiente paso solo aparecen para el jefe y el analista vigente. El traspaso no modifica el estado ni la revisión técnica, por lo que una simulación vigente se mantiene utilizable.

## Migración y verificación

Aplicar `AddRequirementProposalsAndHandoffs` con `SupplyRequestsDbContext` según el README. Crea `supply_requests.requirement_proposals` y añade columnas anulables a `request_assignment_history` para conservar filas previas.

```powershell
pwsh -NoProfile -File tests/run-tests.ps1 -Story US-TB01 -Level All
pwsh -NoProfile -File tests/run-tests.ps1 -Story US-TB05 -Level All
```

- Unitarias: `RequirementProposalTests.cs` y `RequestWorkflowTests.cs`.
- Integración: `RequirementProposalAcceptanceTests.cs` y la regresión de revisión técnica en `RequestWorkflowAcceptanceTests.cs`.
- BDD: `RequirementAndHandoff.feature`.
