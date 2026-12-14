import { PasoRecorrido } from '../../components/recorrido/recorrido.component';

export const RECORRIDO_RESPONSABLES: PasoRecorrido[] = [
  {
    selector: '[data-ayuda="agregar"]', titulo: 'Agrega un correo',
    texto: 'Escribe el correo de quien debe recibir los avisos y toca «Agregar».',
  },
  {
    selector: '[data-ayuda="reporte"]', titulo: 'Reporte del sistema',
    texto: 'El reporte técnico diario. Los correos nuevos lo traen marcado: desmárcalo si no le corresponde.',
  },
  {
    selector: '[data-ayuda="botiquines"]', titulo: 'Avisos de botiquines',
    texto: 'Avisa de los botiquines no conformes y los insumos por vencer. Si nadie lo tiene marcado, no se envían.',
  },
  {
    selector: '[data-ayuda="activo"]', titulo: 'Pausar los correos',
    texto: 'Si lo apagas, esa persona no recibe nada, pero sigue en la lista.',
  },
];
