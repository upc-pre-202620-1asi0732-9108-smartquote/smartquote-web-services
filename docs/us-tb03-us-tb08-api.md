# US-TB03 y US-TB08 · Comparación y exportación histórica

EvaluationSimulation lee las instantáneas de la ejecución seleccionada y la definición exacta del escenario versionado. Las dos operaciones son de solo lectura. Se pueden utilizar con ejecuciones que dejaron de estar vigentes para aprobar. Los resultados conservan sus datos históricos y las lecturas no consultan SUNAT.

| Operación | Rol | Resultado |
| --- | --- | --- |
| `GET /api/v1/simulations/{baseRunId}/comparison?targetRunId={targetRunId}` | Jefe de adquisiciones | `200` con cambios entre dos ejecuciones guardadas. Deben corresponder a la misma solicitud y ser del modo de proveedor único. |
| `GET /api/v1/simulations/{runId}/comparative-export` | Analista o jefe de adquisiciones | `200` con un archivo `smartquote-simulacion-{runId}.xlsx`. El tipo de contenido es `application/vnd.openxmlformats-officedocument.spreadsheetml.sheet`. |

Un run inexistente devuelve `404`. La comparación sin `targetRunId` devuelve `400`. Comparar solicitudes distintas o usar el modo distribuido en la comparación global devuelve `422`. Las reglas del JWT y los roles existentes determinan `401` o `403`.

## US-TB03 · Interpretar el resultado

- `weightsChanged` indica si cambió el peso de algún criterio presente en ambos resultados. `canAttributeChangesToWeights` es verdadero cuando hubo cambios de pesos y no se detectaron otras diferencias entre las entradas persistidas.
- `inputDifferences` devuelve los códigos y, cuando aplican, el ID de cotización y los valores base y destino. Se comprueban la revisión técnica, los ítems y requisitos, las versiones de ofertas, las reglas de los criterios, el tipo de cambio y los resultados de vigencia y habilitación.
- `baseLeader` y `targetLeader` conservan la recomendación registrada. `leaderChanged` compara cotizaciones y `leadingSupplierChanged` compara proveedores. `quotationsWithSameStoredScore` lista la igualdad de puntaje con la precisión almacenada y conserva la recomendación decidida por el motor.
- `suppliers[].quotations[]` conserva cada oferta aunque un proveedor tenga varias. `rankChange` es posición base menos posición destino, por lo que una mejora es positiva. El cambio de puntaje y de aporte por criterio es destino menos base. Los deltas son nulos cuando alguno de los dos valores no se puede comparar.
- Los estados `Ranked`, `Excluded`, `Absent`, `NotRanked` y `NotEvaluated` distinguen el resultado guardado de la falta de una oferta o de su evaluación. Los criterios se alinean por su categoría, modo y destino y se verifica que sus reglas y unidades coincidan. También se devuelven los motivos de exclusión guardados.

## US-TB08 · Contenido de la descarga

Infraestructura genera el archivo con [Open XML SDK](https://www.nuget.org/packages/DocumentFormat.OpenXml/3.3.0). El libro incluye **Resumen**, **Criterios**, **Ofertas** y **Partidas ofertadas**. Para una simulación normal se añaden **Aportes por criterio** y **Exclusiones**. Para una distribuida se añaden **Asignaciones** y **Candidatos por ítem**, con totales por partida y cobertura. Las simulaciones distribuidas no muestran un ranking global.

La descarga conserva precios y moneda de origen, total comparable en PEN, plazos, pesos, ranking y exclusiones cuando están disponibles. El resumen incluye moneda, tasa usada, publicación, fecha de consulta y fuente. Los importes, pesos y plazos se escriben como números. Los nombres y otros valores externos se escriben como texto. Si falta un dato histórico, se indica como no disponible o se deja la celda sin valor numérico.

## Migración y pruebas

Aplicar `AddSimulationOperationDate` en `EvaluationSimulationDbContext`. Agrega una fecha comercial anulable al run. Las nuevas ejecuciones guardan la misma fecha que usa el motor para decidir vencimientos; las antiguas conservan los resultados de exclusión registrados sin asumir una fecha.

```powershell
pwsh -NoProfile -File tests/run-tests.ps1 -Story US-TB03 -Level All
pwsh -NoProfile -File tests/run-tests.ps1 -Story US-TB08 -Level All
```

Pruebas unitarias en `HistoricalSimulationComparisonTests.cs`, integración y validación del XLSX en `HistoricalSimulationAcceptanceTests.cs`, y Gherkin ejecutable en `SimulationHistory.feature`.
