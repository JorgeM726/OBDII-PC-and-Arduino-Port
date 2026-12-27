using ObdReader.Mobile.Presentation.Upkeep;
using static ObdReader.Mobile.Presentation.Upkeep.UpkeepKind;

namespace ObdReader.Mobile.Presentation.Vehicles;

/// <summary>
/// El programa de mantenimiento de la D-Max TFR/TFS 85 y 86 (motores 4JJ1 y 4JK1) con caja manual, del manual del propietario de noviembre de 2014, primera
/// edición: páginas 6-123 a 6-127. De él salen los intervalos, las medidas y las páginas; los nombres y las explicaciones son nuestros. Otras ediciones traen otros
/// intervalos: la del Reino Unido pide cada 10,000 km varias que esta pide cada 5,000. No están las de caja automática ni las que el manual pide solo a los
/// "primeros 5,000 km" (o 10,000) de una camioneta nueva.
/// </summary>
public static class DMaxUpkeep
{
    private const string Engine = "Motor", Fuel = "Combustible", Cooling = "Enfriamiento", Gearbox = "Embrague y caja", Axles = "Cardán y ejes",
        Steering = "Dirección", Brakes = "Frenos", Suspension = "Suspensión", Wheels = "Ruedas", Body = "Cabina y chasis";

    private const string OnLight = "Cuando se encienda su luz en el tablero";

    // Los intervalos que se repiten.
    private static UpkeepTask Every5(UpkeepKind kind = Inspect, bool only4x4 = false) => new(kind, 5_000, 6, Only4x4: only4x4);

    private static UpkeepTask Every10(UpkeepKind kind = Inspect, SevereInterval? severe = null, bool only4x4 = false) => new(kind, 10_000, 12, severe, only4x4);

    private static UpkeepTask Every20(UpkeepKind kind = Inspect, SevereInterval? severe = null, bool only4x4 = false) => new(kind, 20_000, 24, severe, only4x4);

    private static UpkeepTask Every40(UpkeepKind kind = Replace, SevereInterval? severe = null) => new(kind, 40_000, 48, severe);

    private static readonly SevereInterval Oil = new(5_000, Roads.Dust, Roads.ShortTrips | Roads.Cold), GearOil = new(20_000, Roads.Rough),
        Joints = new(5_000, Roads.Rough, Roads.Dust), BrakeWear = new(5_000, Roads.ShortTrips, Roads.Rough, Roads.Dust);

    public static IReadOnlyList<UpkeepItem> Items { get; } =
    [
        // ------------------------------------------------------------------ motor
        new("aceite", Engine, "Aceite del motor", "Lubrica y enfría el motor. Con el uso se ensucia y deja de proteger. Se cambia junto con su filtro.", Every20(Replace, Oil))
        {
            Pages = "6-20",
            Steps =
            [
                "Con la camioneta en plano y el motor tibio, apágalo y espera media hora.",
                "Quita la tapa por donde se echa el aceite. Pon un recipiente debajo, saca el tapón de abajo del motor y espera a que solo gotee.",
                "Cambia el filtro. Pon el tapón con empaque nuevo.",
                "Echa la cantidad que dice tu manual para el 4JK1, espera 5 minutos sin arrancar y mide con la varilla.",
            ],
            Care = "El aceite caliente quema. No arranques hasta haber medido. El usado se lleva a donde lo reciban: no se tira.",
        },
        new("filtro-aceite", Engine, "Filtro de aceite", "Atrapa la suciedad del aceite. Uno viejo ensucia el aceite nuevo.", Every20(Replace, Oil))
        {
            Pages = "6-28",
            Steps =
            [
                "Con el aceite ya escurrido, afloja el filtro con una llave de filtros. Ten un trapo a mano: todavía trae aceite.",
                "Limpia la base donde asienta y moja con aceite limpio el empaque del filtro nuevo.",
                "Enróscalo a mano hasta que el empaque toque, y dale dos tercios de vuelta más con la llave.",
                "Después de medir el aceite, arranca y revisa que no gotee.",
            ],
        },
        new("nivel-aceite", Engine, "Nivel y fugas de aceite", "Si el aceite baja, gotea o se contamina, hay que encontrar la causa a tiempo.", Every10())
        {
            Pages = "6-20 y 6-21",
            Steps =
            [
                "En plano y con el motor frío, o apagado desde hace media hora, saca la varilla, límpiala, métela hasta el fondo y vuelve a sacarla.",
                "Mírala por los dos lados: el aceite debe quedar entre las marcas MIN y MAX.",
                "Fíjate en cómo está: si se ve lechoso, muy aguado o huele a diésel, o si pasa de MAX sin que le hayas echado, hay que cambiarlo y buscar por qué.",
                "Busca manchas en el suelo donde la estacionas, y aceite alrededor del filtro y del tapón.",
                "Si está cerca de MIN, agrega poco a poco del mismo aceite, espera 5 minutos y vuelve a medir. Nunca pases de MAX: de más también daña el motor.",
            ],
            Care = "No la uses con el aceite por debajo de MIN, ni lechoso.",
        },
        new("ralenti", Engine, "Ralentí y aceleración", "Que el motor se quede parejo cuando no aceleras y suba parejo cuando aceleras.", Every10())
        {
            Pages = "6-19",
            Steps =
            [
                "En neutral y con el freno de mano puesto, arranca y deja que caliente.",
                "Sin acelerar, las RPM deben quedarse quietas. En vivo te muestra el número.",
                "Maneja un poco y acelera suave: debe subir sin tirones ni golpeteo, y el pedal no debe pegarse.",
            ],
            Care = "Si algo de eso falla, detente en un lugar seguro y llévala al taller.",
        },
        new("correa", Engine, "Faja del ventilador", "Mueve el alternador. Si se rompe, la batería deja de cargar y el motor se puede calentar.", Every10())
        {
            Pages = "6-39",
            Steps =
            [
                "Con el motor frío, o apagado desde hace media hora, busca grietas, hilos sueltos o partes brillosas.",
                "Presiona fuerte con el pulgar a la mitad, entre las dos poleas: debe ceder menos de un centímetro. La medida exacta está en tu manual.",
                "Si está agrietada, floja o rechina, que la ajusten o la cambien en el taller.",
            ],
            Care = "Nunca acerques las manos ni la ropa con el motor encendido.",
        },
        new("escape", Engine, "Escape", "Que no tenga fugas, golpes ni soportes sueltos. Una fuga puede meter gases a la cabina.",
            Every10(severe: new(5_000, Roads.ShortTrips, Roads.Rough, Roads.Cold))),
        new("mangueras-motor", Engine, "Mangueras del motor", "Todas las que se ven al abrir el capó: que no estén duras, agrietadas, infladas ni tapadas.", Every10()),
        new("valvulas", Engine, "Holgura de las válvulas", "El espacio que necesitan las válvulas para cerrar bien. Hay que destapar el motor y medir: es trabajo de taller.", Every40(Inspect)),
        new("filtro-aire", Engine, "Filtro de aire", "Evita que el polvo entre al motor. Sucio, la camioneta pierde fuerza y gasta más.",
            new UpkeepTask(Inspect, 5_000, 6, new(2_500, Roads.Dust)), Every40(Replace, new(20_000, Roads.Dust)))
        {
            Pages = "6-43",
            Steps =
            [
                "Con el motor apagado, suelta los dos broches de la tapa y saca el filtro hacia arriba.",
                "Limpia el polvo de la caja y de la tapa.",
                "Sopla el filtro con aire comprimido, a no más de 100 psi y sin pegar la pistola, por la cara que va hacia arriba, que es la limpia. Al revés, el polvo se queda metido.",
                "Míralo contra la luz: si tiene roturas o partes delgadas, cámbialo.",
                "Ponlo en la misma posición y cierra bien los dos broches. Limpia la válvula de abajo de la caja.",
            ],
            Care = "No arranques sin el filtro puesto.",
        },

        // ------------------------------------------------------------------ combustible
        new("filtro-combustible", Fuel, "Filtro de combustible", "Detiene la suciedad del diésel antes de la bomba y los inyectores. El cambio se hace en el taller.",
            new UpkeepTask(Replace, Cue: OnLight)) { Pages = "4-69 y 6-46" },
        new("prefiltro-combustible", Fuel, "Prefiltro de combustible", "Un primer filtro, antes del principal. Se cambian los dos juntos, en el taller.",
            new UpkeepTask(Replace, Cue: OnLight)) { Pages = "4-69 y 6-46" },
        new("agua-combustible", Fuel, "Agua en el filtro de combustible", "El filtro separa el agua que trae el diésel. Cuando se junta mucha, se enciende una luz y hay que sacarla.",
            new UpkeepTask(Drain, Cue: OnLight))
        {
            Pages = "4-68 y 6-46",
            Steps =
            [
                "Apaga el motor, lejos de cualquier llama.",
                "El agua sale por el tapón que el filtro tiene abajo. Ponle una manguera que caiga en un bote, para no regar diésel.",
                "Con el tapón flojo, bombea a mano con la bombita de arriba: entre 10 y 20 veces suelen bastar.",
                "Cuando ya salga solo diésel, cierra bien y bombea un poco más para volver a llenar el filtro.",
                "Al arrancar puede tardar algo más de lo normal. Comprueba que la luz se apagó y que el tapón no gotea.",
            ],
            Care = "No sigas manejando con esa luz encendida: el agua daña la inyección. Lo que sale trae diésel: no va al drenaje.",
        },
        new("tanque", Fuel, "Tanque de combustible", "Que esté bien sujeto y sin golpes, óxido ni fugas.", Every20()),
        new("mangueras-combustible", Fuel, "Mangueras de combustible", "Que no estén agrietadas, aplastadas ni húmedas de diésel.", Every10()),

        // ------------------------------------------------------------------ enfriamiento
        new("refrigerante", Cooling, "Refrigerante", "Enfría el motor y lo protege del óxido. Con los años pierde esa protección. El cambio se hace en el taller.", new UpkeepTask(Replace, Months: 24))
        {
            Pages = "6-32",
            Care = "Es tóxico: guárdalo lejos de niños y animales. El plazo vale con el refrigerante que recomienda Isuzu.",
        },
        new("mezcla-refrigerante", Cooling, "Mezcla del refrigerante", "Que no tenga agua de más, porque se oxida, ni de menos, porque enfría peor. En el taller lo miden con unas gotas.", Every10()),
        new("fugas-refrigerante", Cooling, "Nivel y fugas de refrigerante", "Sin refrigerante, el motor se calienta y se puede dañar en minutos.", Every10())
        {
            Pages = "6-35",
            Steps =
            [
                "Con el motor frío, mira el depósito: el nivel debe estar entre MIN y MAX.",
                "Quita la tapa del radiador con un trapo grueso, poco a poco: debe estar lleno hasta el cuello.",
                "Busca manchas en el suelo y en las mangueras del radiador.",
                "Si falta, completa en el depósito hasta cerca de MAX con la misma mezcla.",
            ],
            Care = "Nunca lo abras caliente: el vapor quema. Si baja seguido, hay una fuga: llévala al taller.",
        },

        // ------------------------------------------------------------------ embrague y caja
        new("liquido-embrague", Gearbox, "Líquido del embrague", "Lleva la fuerza de tu pie hasta el embrague. Con caja manual comparte el depósito con el de frenos, cada uno en su parte. El cambio se hace en el taller.", Every10(), Every40())
        {
            Pages = "6-86",
            Steps =
            [
                "Mira la parte del embrague, no la de los frenos: el nivel debe estar entre MIN y MAX. Si no se distingue, mece un poco la camioneta.",
                "Si falta, limpia alrededor de la tapa y completa con el líquido que pide tu manual, de un envase que estuviera cerrado.",
                "Cierra bien la tapa: el líquido absorbe la humedad del aire.",
            ],
            Care = "No mezcles marcas. Daña la pintura y la piel: lava con agua lo que caiga. Si baja rápido, llévala al taller.",
        },
        new("pedal-embrague", Gearbox, "Pedal del embrague", "Cuánto baja y cuánto se mueve antes de empezar a trabajar. Si cambia, los cambios raspan o el embrague patina.", Every10()),
        new("aceite-caja", Gearbox, "Aceite de la caja", "Lubrica los engranajes de la caja manual. Se revisa y se cambia desde abajo.", Every20(), Every40(Replace, GearOil)),
        new("aceite-transferencia", Gearbox, "Aceite de la transferencia", "La transferencia manda la fuerza a las ruedas de adelante. Tiene su propio aceite.",
            Every20(only4x4: true), new UpkeepTask(Replace, Severe: GearOil, Only4x4: true)),
        new("fugas-caja", Gearbox, "Fugas de la caja", "Que la caja, y la transferencia si es 4x4, estén secas por fuera. Una mancha rojiza o café en el suelo es la señal.", Every5()),
        new("palanca", Gearbox, "Palanca de cambios", "Que no tenga juego de más y que todos los cambios entren bien.", Every20()),

        // ------------------------------------------------------------------ cardán y ejes
        new("cardan", Axles, "Uniones del cardán", "El cardán es la barra que lleva la fuerza a las ruedas. Sus tornillos no deben estar flojos.", Every10()),
        new("crucetas", Axles, "Crucetas y manguito del cardán", "Las crucetas dejan que el cardán se doble, y el manguito, que se alargue y se encoja. Gastados, suenan al arrancar o vibran. En la 4x4 se engrasan los dos.",
            Every10(severe: Joints), Every10(Lubricate, Joints, only4x4: true)),
        new("aceite-diferencial", Axles, "Aceite de los diferenciales", "El de atrás, y el de adelante si es 4x4. Lubrica los engranajes que mueven las ruedas.", Every20(), Every40(Replace, GearOil)),
        new("fugas-ejes", Axles, "Fugas en los ejes", "Que los diferenciales y las puntas de los ejes estén secos. Una fuga puede llegar a los frenos.", Every5()),
        new("aceite-4x4", Axles, "Aceite del sistema 4x4", "El del mecanismo que conecta la doble tracción en marcha.", Every20(only4x4: true)),
        new("hules-semiejes", Axles, "Hules de los semiejes", "Los fuelles que guardan la grasa de los semiejes de adelante. Rotos, entra tierra y se dañan.", Every20(only4x4: true)),
        new("carcasa-eje", Axles, "Carcasa del eje", "Que no esté doblada, golpeada ni rajada.", Every20()),
        new("semiejes", Axles, "Semiejes", "Las barras que mueven cada rueda. Que no estén torcidas ni dañadas.", Every20()),

        // ------------------------------------------------------------------ dirección
        new("liquido-direccion", Steering, "Líquido de la dirección", "Hace que el volante se sienta suave. El cambio se hace en el taller.", Every5(), Every40())
        {
            Pages = "6-89",
            Steps =
            [
                "Mira su depósito, dentro del capó: el nivel debe estar entre MIN y MAX.",
                "Si falta, limpia alrededor de la tapa y completa hasta MAX con el que pide tu manual, sin mezclar marcas.",
            ],
        },
        new("fugas-direccion", Steering, "Fugas de la dirección", "Que las mangueras, la bomba y la caja de dirección estén secas. Si el volante se pone duro o zumba, puede faltar líquido.", Every5()) { Pages = "6-89" },
        new("flojedad-direccion", Steering, "Piezas de la dirección", "Las barras y uniones entre el volante y las ruedas. Que no tengan juego ni golpes.", Every10(severe: new(5_000, Roads.Rough))),
        new("mangueras-direccion", Steering, "Mangueras de la dirección", "Trabajan con mucha presión. Que no estén agrietadas ni húmedas.", Every10(), new UpkeepTask(Replace, 80_000, 96)),
        new("juego-volante", Steering, "Juego del volante", "Cuánto se mueve el volante antes de que las ruedas respondan.", Every5())
        {
            Pages = "6-88",
            Steps =
            [
                "Con el motor encendido, detenido y las ruedas derechas, gira el volante suave a un lado y al otro.",
                "Fíjate cuánto se mueve la orilla del volante antes de que empiecen a moverse las llantas. Lo normal es de 1 a 3 cm.",
                "Muévelo también hacia arriba, abajo, adelante y atrás: no debe sentirse flojo.",
            ],
            Care = "Si tiene juego de más, llévala al taller antes de seguir usándola.",
        },
        new("manejo-direccion", Steering, "Cómo se siente la dirección", "Al manejar en recto no debe jalar a un lado ni vibrar, y al salir de una curva el volante debe regresar solo.", Every5()),
        new("giro", Steering, "Giro completo", "Que las ruedas giren lo mismo a la izquierda que a la derecha, sin rozar.", Every20()),
        new("alineacion", Steering, "Alineación", "Que las ruedas apunten derecho. Desalineada, gasta las llantas de un lado y jala.", Every20()),
        new("rotulas-direccion", Steering, "Rótulas de la dirección", "Las uniones que giran entre las barras y las ruedas. Que no tengan juego ni pierdan grasa.", Every10()),
        new("hules-direccion", Steering, "Hules de las rótulas de la dirección", "Que no estén rotos: por ahí entran agua y tierra.", Every10()),

        // ------------------------------------------------------------------ frenos
        new("liquido-frenos", Brakes, "Líquido de frenos", "Lleva la fuerza del pedal hasta las ruedas. Con los años absorbe agua y frena peor. Con caja manual comparte el depósito con el del embrague, cada uno en su parte. El cambio se hace en el taller.", Every20(), Every40())
        {
            Pages = "6-50",
            Steps =
            [
                "Mira la parte de los frenos, no la del embrague: el nivel debe estar entre MIN y MAX. Si no se distingue, mece un poco la camioneta.",
                "Si falta, limpia alrededor de la tapa y completa con el que pide tu manual, de un envase que estuviera cerrado. No pases de MAX.",
                "Cierra bien la tapa.",
            ],
            Care = "Si baja rápido puede haber una fuga, o las pastillas estar gastadas: llévala al taller. No mezcles marcas, y lava con agua lo que caiga en la pintura o la piel.",
        },
        new("fugas-frenos", Brakes, "Fugas de los frenos", "Que no haya líquido en las ruedas, las mangueras ni bajo el pedal.", Every5()) { Care = "Si encuentras una, no la manejes: llévala en grúa." },
        new("freno-funciona", Brakes, "Que frene bien", "Que frene con fuerza y en línea recta.", Every5())
        {
            Steps =
            [
                "En un lugar amplio, seco y sin nadie atrás, maneja despacio.",
                "Frena: debe detenerse con fuerza, sin jalar a un lado, sin ruidos y sin que vibre el pedal.",
            ],
            Care = "Si algo falla, no la uses hasta que la revisen.",
        },
        new("pastillas", Brakes, "Pastillas y discos de adelante", "Que a las pastillas les quede material y que los discos no estén rayados ni gastados. Un chillido al frenar suele ser la señal.", Every10(severe: BrakeWear)),
        new("tambores", Brakes, "Zapatas y tambores de atrás", "Que a las zapatas les quede material. Hay que quitar las ruedas y los tambores: es trabajo de taller.", Every10(severe: BrakeWear)),
        new("pedal-freno", Brakes, "Pedal del freno", "Que baje lo normal y se sienta firme.", Every5())
        {
            Pages = "6-53",
            Steps =
            [
                "Con el motor apagado, pisa fuerte unas 10 veces. Luego empuja el pedal con la mano: debe moverse de 6 a 10 mm antes de ponerse duro.",
                "Arranca, espera un minuto y pisa a fondo: deben quedar por lo menos 8.5 cm hasta el piso.",
                "Mantenlo pisado: no debe irse hundiendo ni sentirse esponjoso.",
            ],
            Care = "Si se hunde o se siente esponjoso puede tener aire o una fuga: llévala al taller cuanto antes.",
        },
        new("mangueras-frenos", Brakes, "Mangueras y tubos de los frenos", "Que no estén rajados, inflados ni flojos, y que no rocen con nada.", Every10())
        {
            Steps =
            [
                "Para alcanzar las de adelante, gira las ruedas todo a un lado y luego al otro. Las de atrás se ven desde abajo.",
                "Pásales la mano: no debe haber rajaduras, bolas ni humedad, y nada debe rozarlas, ni con las ruedas giradas.",
            ],
            Care = "Con cualquier daño, no la manejes hasta repararla.",
        },
        new("freno-mano", Brakes, "Freno de mano", "Que la detenga por sí solo en una cuesta seca.", Every5()),
        new("palanca-freno-mano", Brakes, "Palanca del freno de mano", "Cuántos clics sube antes de quedar firme. Si son de más no detiene bien; si son de menos, puede ir rozando.", Every5())
        {
            Pages = "6-56",
            Steps =
            [
                "En plano y con el pedal del freno pisado, bájala del todo.",
                "Jálala despacio y cuenta los clics hasta que quede firme: deben ser de 6 a 9. Si no, que la ajusten en el taller.",
            ],
        },
        new("cables-freno-mano", Brakes, "Cables del freno de mano", "Que no estén flojos, deshilachados ni trabados en sus guías.", Every5()),
        new("trinquete", Brakes, "Trinquete del freno de mano", "Los dientes que sostienen la palanca arriba. Que no estén gastados: la palanca no debe zafarse.", Every10()),

        // ------------------------------------------------------------------ suspensión
        new("resortes", Suspension, "Hojas y resortes", "Que no tengan hojas quebradas ni resortes rotos.", Every10()),
        new("soportes-suspension", Suspension, "Soportes de la suspensión", "Donde la suspensión se une al chasis. Que no estén flojos ni dañados.", Every10()),
        new("fugas-amortiguadores", Suspension, "Fugas de los amortiguadores", "Que estén secos. Con aceite por fuera, ya no trabajan bien.", Every10()),
        new("amortiguadores", Suspension, "Soportes de los amortiguadores", "Que sus tornillos no estén flojos. Si golpean en los baches, puede ser eso.", Every10()),
        new("hules-suspension", Suspension, "Hules de la suspensión", "Los bujes entre las piezas de metal. Gastados, rechina y golpea.", Every10()),
        new("altura", Suspension, "Altura pareja", "Que no esté más baja de un lado: los resortes se vencen con los años. Mírala de frente y de atrás, vacía y en plano.", Every20()),
        new("hules-rotulas", Suspension, "Hules de las rótulas de la suspensión", "Que no estén rotos: por ahí entran agua y tierra.", Every10()),

        // ------------------------------------------------------------------ ruedas
        new("tuercas", Wheels, "Tuercas de las ruedas", "Que estén apretadas a la fuerza correcta: ni flojas, ni de más.", Every10(Tighten))
        {
            Pages = "6-85",
            Steps =
            [
                "Con las ruedas en el suelo, usa una llave de torque a 120 N·m, que son 87 lb·pie.",
                "Apriétalas en cruz, una y luego la de enfrente, no en círculo.",
                "Después de cambiar una llanta, vuelve a apretarlas a los 50 o 100 km.",
            ],
            Care = "No uses un tubo ni el pie para apretar más: se puede romper el perno.",
        },
        new("aros", Wheels, "Aros", "Que no estén rajados ni doblados, y que no falte ninguna tuerca.", Every10())
        {
            Pages = "6-61 y 6-79",
            Steps =
            [
                "Cuenta las tuercas de cada rueda: que no falte ni haya pernos quebrados.",
                "Busca rajaduras, y óxido que salga de las tuercas: es señal de que están flojas.",
                "La punta de los pernos debe sobresalir lo mismo en todas.",
            ],
            Care = "Con cualquiera de esas señales no la manejes: la rueda se puede soltar. Revisa también las del otro lado.",
        },
        new("grasa-baleros", Wheels, "Grasa de los baleros de adelante", "Los baleros dejan girar las ruedas. Se desarman, se limpian y se les pone grasa nueva: es trabajo de taller.", new UpkeepTask(Replace, 30_000, 36)),
        new("baleros", Wheels, "Baleros de las ruedas", "Que no tengan juego. Si zumban más al ir más rápido, ya están gastados.", Every10()),
        new("llantas", Wheels, "Presión y estado de las llantas", "Con poca presión se calientan y se pueden reventar; con mucha, la camioneta frena y agarra peor.", Every10())
        {
            Pages = "6-58 a 6-60",
            Steps =
            [
                "Mide en frío, antes de manejar. La presión depende de la medida que trae escrita la llanta: 245/70R16, 29 psi adelante y 41 atrás; 255/65R17, 29 y 36; 205R16C, 38 y 58.",
                "Si la tuya es otra, usa la de la etiqueta en la puerta del conductor o la de la página 6-59.",
                "Mide también la de repuesto.",
                "Busca clavos, rajaduras y bolas a los lados.",
                "Mira los indicadores de desgaste entre los surcos: si ya quedaron al ras, toca cambiarla.",
            ],
            Care = "Con una rajadura, una bola o muy desinflada, no la manejes hasta cambiarla o repararla. El manual aconseja mirarlas todos los días.",
        },
        new("rotacion", Wheels, "Rotación de las llantas", "Cambiarlas de lugar para que se gasten parejo.", new UpkeepTask(Rotate, Cue: "Cuando el desgaste no sea parejo"))
        {
            Pages = "6-63",
            Care = "Aprieta otra vez las tuercas a los 50 o 100 km.",
        },

        // ------------------------------------------------------------------ cabina y chasis
        new("filtro-cabina", Body, "Filtro del aire acondicionado", "Limpia el aire que entra a la cabina. Sucio, sopla menos y huele mal.", new UpkeepTask(Replace, 15_000, 12)),
        new("tornillos", Body, "Tornillos del chasis", "Los demás tornillos y tuercas del chasis y la carrocería. Que no haya flojos.", Every10()),
    ];

    /// <summary>El de esa llave, con lo que se le hizo. null si es de otra versión.</summary>
    public static (UpkeepItem Item, UpkeepTask Task)? Find(string key) =>
        Items.SelectMany(i => i.Tasks.Select(t => (Item: i, Task: t))).Where(x => x.Item.KeyOf(x.Task) == key).Select(x => ((UpkeepItem, UpkeepTask)?)x).FirstOrDefault();
}
