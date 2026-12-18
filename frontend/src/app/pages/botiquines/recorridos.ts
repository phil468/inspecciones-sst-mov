import { PasoRecorrido } from '../../components/recorrido/recorrido.component';

/** Los pasos que el usuario no puede usar no aparecen: su botón no está en la pantalla. */
export const RECORRIDO_LISTA: PasoRecorrido[] = [
  {
    selector: '[data-ayuda="pendientes"]', titulo: 'Pendientes',
    texto: 'Aquí están los botiquines que todavía no tienen su inspección de este mes.',
  },
  {
    selector: '[data-ayuda="botiquin"]', titulo: 'Inspecciona un botiquín',
    texto: 'Toca un botiquín para empezar su inspección. Al registrarla, sale de esta lista.',
  },
  {
    selector: '[data-ayuda="buscar"]', titulo: 'Busca',
    texto: 'Escribe el código, la sede o la placa del vehículo para encontrarlo más rápido.',
  },
  {
    selector: '[data-ayuda="inspeccionados"]', titulo: 'Inspeccionados',
    texto: 'Las inspecciones ya registradas. Puedes ver otros meses y qué le falta a cada botiquín no conforme.',
  },
  {
    selector: '[data-ayuda="usos"]', titulo: 'Usos',
    texto: 'Lo que el personal tomó de los botiquines y registró con el código QR. El número indica cuántos faltan revisar.',
  },
  {
    selector: '[data-ayuda="excel"]', titulo: 'Excel SIG-FR-055',
    texto: 'Descarga el formato ya lleno, de botiquines fijos o de movilidades.',
  },
  {
    selector: '[data-ayuda="habilitar"]', titulo: 'Habilita a otra persona',
    texto: 'Permite que alguien inspeccione por un tiempo, como máximo hasta fin de mes.',
  },
  {
    selector: '[data-ayuda="ayuda"]', titulo: '¿Dudas?',
    texto: 'Toca este botón cada vez que quieras volver a ver esta guía.',
  },
];

export const RECORRIDO_INSPECCION: PasoRecorrido[] = [
  {
    selector: '[data-ayuda="cantidad"]', titulo: 'Cuenta cada insumo',
    texto: 'Anota cuántas unidades hay. Si no queda ninguna, pon 0.',
  },
  {
    selector: '[data-ayuda="vence"]', titulo: 'Fecha de vencimiento',
    texto: 'Si hay varias unidades, anota la fecha más próxima.',
  },
  {
    selector: '[data-ayuda="estado"]', titulo: 'Estado del insumo',
    texto: 'Cambia solo según lo que anotes. «Falta» o «Vencido» dejan el botiquín no conforme.',
  },
  {
    selector: '[data-ayuda="minimos"]', titulo: 'Atajo',
    texto: 'Llena con el mínimo lo que no contaste. Úsalo solo si ya comprobaste que está completo.',
  },
  {
    selector: '[data-ayuda="foto"]', titulo: 'Foto del botiquín',
    texto: 'Es obligatoria. Tómala en el momento o elígela de la galería.',
  },
  {
    selector: '[data-ayuda="firma"]', titulo: 'Firma',
    texto: 'Es opcional. Puedes guardarla para no dibujarla cada vez.',
  },
  {
    selector: '[data-ayuda="resultado"]', titulo: 'Resultado',
    texto: 'Dice si el botiquín queda conforme, o qué falta por completar.',
  },
  {
    selector: '[data-ayuda="registrar"]', titulo: 'Registra la inspección',
    texto: 'Revisa bien antes: después no se puede editar. Si sales sin registrar, se pierde lo anotado.',
  },
];

export const RECORRIDO_CATALOGO: PasoRecorrido[] = [
  {
    selector: '[data-ayuda="botiquin"]', titulo: 'Los botiquines',
    texto: 'Toca uno para ver su ficha y su código QR. Las etiquetas avisan si está no conforme o sin inspección este mes.',
  },
  {
    selector: '[data-ayuda="buscar"]', titulo: 'Busca',
    texto: 'Escribe el código, la sede o la placa del vehículo.',
  },
  {
    selector: '[data-ayuda="filtros"]', titulo: 'Filtra',
    texto: 'Muestra solo fijos o portátiles. Los inactivos están ocultos: cámbialo aquí para verlos.',
  },
  {
    selector: '[data-ayuda="qr"]', titulo: 'Imprime los códigos QR',
    texto: 'Descarga las etiquetas de los botiquines que ves en la lista. Filtra antes si solo quieres algunos.',
  },
  {
    selector: '[data-ayuda="insumos"]', titulo: 'Insumos y mínimos',
    texto: 'Aquí está qué debe tener cada tipo de botiquín y en qué cantidad.',
  },
  {
    selector: '[data-ayuda="nuevo"]', titulo: 'Agrega un botiquín',
    texto: 'Toca «+» para registrar uno nuevo.',
  },
  {
    selector: '[data-ayuda="ayuda"]', titulo: '¿Dudas?',
    texto: 'Este botón está en todas las pantallas del catálogo. Tócalo para ver la guía de cada una.',
  },
];

export const RECORRIDO_FICHA_BOTIQUIN: PasoRecorrido[] = [
  {
    selector: '[data-ayuda="tipo"]', titulo: 'Fijo o portátil',
    texto: 'El fijo está en una sede; el portátil, en un vehículo. Cada tipo tiene su propia lista de insumos.',
  },
  {
    selector: '[data-ayuda="codigo"]', titulo: 'Código',
    texto: 'Va dentro del QR: si lo cambias, la etiqueta pegada deja de servir y hay que imprimirla de nuevo.',
  },
  {
    selector: '[data-ayuda="sede"]', titulo: 'Sede',
    texto: 'Es obligatoria. Debajo puedes anotar la ubicación exacta, como «Garita».',
  },
  {
    selector: '[data-ayuda="placa"]', titulo: 'Placa',
    texto: 'Es obligatoria. Debajo puedes anotar el tipo de vehículo y la marca.',
  },
  {
    selector: '[data-ayuda="activo"]', titulo: 'Activo',
    texto: 'Desactívalo si el botiquín ya no se usa: no se pedirá inspeccionarlo y se conserva su historial.',
  },
  {
    selector: '[data-ayuda="etiqueta"]', titulo: 'Código QR',
    texto: 'Descarga la imagen o la etiqueta para imprimir. Pégala en el botiquín y escanéala para comprobarla.',
  },
  {
    selector: '[data-ayuda="guardar"]', titulo: 'Guarda',
    texto: 'Los cambios se aplican recién al tocar este botón.',
  },
];

export const RECORRIDO_INSUMOS: PasoRecorrido[] = [
  {
    selector: '[data-ayuda="tipo"]', titulo: 'Elige el tipo',
    texto: 'Los botiquines fijos y los portátiles tienen listas distintas.',
  },
  {
    selector: '[data-ayuda="insumo"]', titulo: 'Los insumos',
    texto: 'Están en el mismo orden que el Excel. Toca uno para ver su mínimo y sus demás datos.',
  },
  {
    selector: '[data-ayuda="nuevo"]', titulo: 'Agrega un insumo',
    texto: 'Se pedirá en todos los botiquines de ese tipo, desde la próxima inspección.',
  },
];

export const RECORRIDO_FICHA_INSUMO: PasoRecorrido[] = [
  {
    selector: '[data-ayuda="minimo"]', titulo: 'Cantidad mínima',
    texto: 'Con menos de esto, el botiquín queda no conforme. Cambiarlo no afecta las inspecciones ya registradas.',
  },
  {
    selector: '[data-ayuda="unidad"]', titulo: 'Unidad',
    texto: 'Cómo se cuenta: unidades, paquetes, pares. Debajo puedes anotar la presentación, como «120 ml».',
  },
  {
    selector: '[data-ayuda="vencimiento"]', titulo: 'Fecha de vencimiento',
    texto: 'Desactívalo en lo que no vence, como la tijera: así no se pedirá la fecha.',
  },
  {
    selector: '[data-ayuda="activo"]', titulo: 'Activo',
    texto: 'Desactívalo para que ya no se pida en las inspecciones.',
  },
  {
    selector: '[data-ayuda="guardar"]', titulo: 'Guarda',
    texto: 'Los cambios se aplican recién al tocar este botón.',
  },
];

export const RECORRIDO_INSPECCION_DETALLE: PasoRecorrido[] = [
  {
    selector: '[data-ayuda="resultado"]', titulo: 'Resultado',
    texto: 'Si el botiquín quedó conforme, cuándo se inspeccionó y quién lo hizo.',
  },
  {
    selector: '[data-ayuda="insumo"]', titulo: 'Insumos',
    texto: 'Cuánto había de cada uno y cuándo vence. «Falta» o «Vencido» es lo que hay que reponer.',
  },
  {
    selector: '[data-ayuda="foto"]', titulo: 'Foto',
    texto: 'La que se tomó al inspeccionar. Si el celular dio su ubicación, puedes abrirla en el mapa.',
  },
  {
    selector: '[data-ayuda="excel"]', titulo: 'Excel SIG-FR-055',
    texto: 'Descarga el formato de este botiquín con todo el año.',
  },
];

export const RECORRIDO_USO: PasoRecorrido[] = [
  {
    selector: '[data-ayuda="persona"]', titulo: 'Quién lo usó',
    texto: 'La persona que lo registró con el código QR, y cuándo.',
  },
  {
    selector: '[data-ayuda="motivo"]', titulo: 'Para qué',
    texto: 'Lo que escribió la persona. Más abajo está qué insumos usó y cuántos.',
  },
  {
    selector: '[data-ayuda="resolver"]', titulo: 'Valida o rechaza',
    texto: 'Para rechazar debes escribir el motivo. La decisión no se puede cambiar después.',
  },
];

export const RECORRIDO_HABILITACIONES: PasoRecorrido[] = [
  {
    selector: '[data-ayuda="persona"]', titulo: 'Personal habilitado',
    texto: 'Qué botiquines puede inspeccionar cada persona y hasta cuándo. Toca una si quieres quitarle el permiso.',
  },
  {
    selector: '[data-ayuda="nuevo"]', titulo: 'Habilita a alguien',
    texto: 'Toca «+» para que otra persona inspeccione por un tiempo, sin cambiar su rol.',
  },
];

export const RECORRIDO_HABILITAR: PasoRecorrido[] = [
  {
    selector: '[data-ayuda="buscar"]', titulo: 'Busca a la persona',
    texto: 'Escribe al menos 3 letras de su nombre, o su DNI: se busca en todo el personal de la empresa. Al elegirla podrás indicar los botiquines y la fecha.',
  },
  {
    selector: '[data-ayuda="sin-usuario"]', titulo: 'Sin usuario',
    texto: 'Puedes habilitarla, pero no podrá ingresar hasta que le den acceso desde Personal.',
  },
  {
    selector: '[data-ayuda="botiquines"]', titulo: 'Qué botiquines',
    texto: 'Déjalo activado para todos, o desactívalo y elige solo algunos.',
  },
  {
    selector: '[data-ayuda="hasta"]', titulo: 'Hasta cuándo',
    texto: 'Como máximo hasta fin de mes. Después de esa fecha, el permiso se quita solo.',
  },
  {
    selector: '[data-ayuda="habilitar"]', titulo: 'Habilita',
    texto: 'La persona podrá inspeccionar desde este momento.',
  },
];
