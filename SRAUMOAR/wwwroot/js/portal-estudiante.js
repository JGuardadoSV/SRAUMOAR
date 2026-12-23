(() => {
    "use strict";

    // Mantener visibles los controles si la fuente de iconos no está disponible.
    document.fonts.load("16px bootstrap-icons").catch(() => []).then(fuentes => {
        if (!fuentes.length) document.body.classList.add("sin-iconos");
    });

    const nav = document.getElementById("navegacion");
    nav.addEventListener("click", event => {
        if (event.target.closest("a") && nav.classList.contains("show")) {
            bootstrap.Collapse.getOrCreateInstance(nav, { toggle: false }).hide();
        }
    });

    const visor = document.getElementById("visor");
    if (visor) {
        const marco = visor.querySelector("iframe");
        visor.addEventListener("show.bs.modal", event => marco.src = event.relatedTarget.dataset.url);
        visor.addEventListener("hidden.bs.modal", () => marco.removeAttribute("src"));
    }

    const selector = document.querySelector(".selector-ciclo");
    if (!selector) return;
    selector.addEventListener("submit", () => {
        selector.action = location.pathname + location.hash;
    });
    const agenda = document.querySelector(".agenda");
    if (agenda) iniciarAgenda(agenda);

    function iniciarAgenda(agenda) {

        // Fechas civiles del ciclo. El mediodía local evita desplazar el día al convertir desde UTC.
        const hoy = new Date(agenda.dataset.hoy + "T12:00:00");
        const desde = agenda.dataset.desde && new Date(agenda.dataset.desde + "T12:00:00");
        const hasta = agenda.dataset.hasta && new Date(agenda.dataset.hasta + "T12:00:00");
        const dias = [...agenda.querySelectorAll(".dias button")];
        const clases = [...agenda.querySelectorAll(".clase")];
        const mes = agenda.querySelector(".mes");
        const fechaLarga = new Intl.DateTimeFormat("es-SV", { dateStyle: "full" });
        const mesAnio = new Intl.DateTimeFormat("es-SV", { month: "long", year: "numeric" });
        let seleccion = hoy;
        function mover(fecha, numero) {
            return new Date(fecha.getFullYear(), fecha.getMonth(), fecha.getDate() + numero, 12);
        }
        function enCiclo(fecha) {
            return (!desde || fecha >= desde) && (!hasta || fecha <= hasta);
        }
        function mostrarDia(fecha) {
            seleccion = fecha;
            const indice = (fecha.getDay() + 6) % 7;
            const titulo = mesAnio.format(fecha).replace(" de ", " ");
            mes.textContent = titulo.charAt(0).toUpperCase() + titulo.slice(1);
            mes.setAttribute("aria-label", mes.textContent + ", volver a hoy");
            agenda.querySelector("[data-fecha]").textContent = fechaLarga.format(fecha);
            dias.forEach((boton, i) => {
                const dia = mover(fecha, i - indice);
                const programado = enCiclo(dia) && clases.some(c => Number(c.dataset.dia) === i + 1);
                boton.querySelector("strong").textContent = dia.getDate();
                boton.setAttribute("aria-label", fechaLarga.format(dia) + (programado ? ", con clases" : ""));
                boton.setAttribute("aria-pressed", i === indice);
                if (+dia === +hoy) boton.setAttribute("aria-current", "date");
                else boton.removeAttribute("aria-current");
                boton.classList.toggle("programado", programado);
                boton.onclick = () => mostrarDia(dia);
            });
            let visibles = 0;
            clases.forEach(clase => {
                clase.hidden = !enCiclo(fecha) || Number(clase.dataset.dia) !== indice + 1;
                if (!clase.hidden) clase.dataset.tono = visibles++ % 3;
            });
            agenda.querySelector("[data-sin-clases]").hidden = visibles !== 0;
        }
        agenda.querySelectorAll("[data-salto]").forEach(boton => {
            boton.addEventListener("click", () => mostrarDia(mover(seleccion, Number(boton.dataset.salto))));
        });
        mes.addEventListener("click", () => mostrarDia(hoy));
        mostrarDia(hoy);
    }

    const bienvenida = document.querySelector("[data-bienvenida]");
    const titulo = document.querySelector("[data-titulo]");
    const paneles = [...document.querySelectorAll("[data-panel]")];
    const avisos = document.getElementById("anuncios");
    const carne = document.getElementById("identificacion");
    function mostrarAvisos(soloNuevos) {
        avisos.querySelectorAll(".aviso").forEach(aviso => {
            aviso.hidden = soloNuevos && aviso.dataset.nuevo !== "si";
        });
        document.querySelector(".indicador")?.remove();
        bootstrap.Modal.getOrCreateInstance(avisos).show();
    }
    function navegar() {
        const destino = location.hash.slice(1);
        if (destino === "historial") {
            location.replace(nav.querySelector('[data-seccion="historial"]').href);
            return;
        }
        if (destino === "avisos" || destino === "carne") {
            history.replaceState(null, "", location.pathname + location.search);
            if (destino === "avisos") mostrarAvisos(false);
            else bootstrap.Modal.getOrCreateInstance(carne).show();
            return;
        }
        if (destino === "contenido") return;
        const clave = destino === "aranceles" ? "pagos" : destino;
        const actual = paneles.find(panel => panel.dataset.panel === clave) || paneles[0];
        paneles.forEach(panel => panel.hidden = panel !== actual);
        bienvenida.hidden = actual !== paneles[0];
        titulo.hidden = !bienvenida.hidden;
        titulo.textContent = actual.dataset.nombre || "";
        document.title = (actual.dataset.nombre || "Inicio") + " · Portal estudiantil UMOAR";
        nav.querySelectorAll("[data-seccion]").forEach(enlace => {
            if (enlace.dataset.seccion === actual.dataset.panel) enlace.setAttribute("aria-current", "page");
            else enlace.removeAttribute("aria-current");
        });
    }
    window.addEventListener("hashchange", () => {
        navegar();
        document.getElementById("contenido").focus({ preventScroll: true });
        window.scrollTo(0, 0);
    });
    document.querySelectorAll('a[href$="#avisos"], a[href$="#carne"]').forEach(enlace => {
        enlace.addEventListener("click", event => {
            event.preventDefault();
            if (enlace.hash === "#avisos") mostrarAvisos(false);
            else bootstrap.Modal.getOrCreateInstance(carne).show();
        });
    });
    const abrirNuevos = !["#avisos", "#carne"].includes(location.hash) && avisos.querySelector('[data-nuevo="si"]');
    navegar();
    if (abrirNuevos) mostrarAvisos(true);

    const foto = document.getElementById("foto");
    const archivo = foto.elements.nuevaFoto;
    const previa = foto.querySelector("img");
    const estado = foto.querySelector("[role=status]");
    const guardar = foto.querySelector("button");
    archivo.addEventListener("change", () => {
        const imagen = archivo.files[0];
        if (previa.src) URL.revokeObjectURL(previa.src);
        previa.hidden = true;
        estado.textContent = "";
        archivo.setCustomValidity("");
        if (!imagen) return;
        if (!["image/jpeg", "image/png"].includes(imagen.type) || imagen.size > 5 * 1024 * 1024) {
            estado.textContent = "Selecciona una imagen JPG o PNG de hasta 5 MB.";
            archivo.setCustomValidity(estado.textContent);
            return;
        }
        previa.src = URL.createObjectURL(imagen);
        previa.hidden = false;
    });
    let fotoMostrada;
    foto.addEventListener("submit", async event => {
        event.preventDefault();
        const datos = new FormData(foto);
        guardar.disabled = archivo.disabled = true;
        estado.textContent = "Guardando…";
        try {
            const respuesta = await fetch(foto.action, { method: "POST", body: datos });
            if (!respuesta.ok || !(await respuesta.json()).success) throw new Error();
            if (fotoMostrada) URL.revokeObjectURL(fotoMostrada);
            fotoMostrada = previa.src;
            document.querySelectorAll(".avatar, .retrato").forEach(contenedor => {
                const imagen = new Image();
                imagen.src = fotoMostrada;
                imagen.alt = "";
                contenedor.replaceChildren(imagen);
            });
            estado.textContent = "Foto actualizada.";
            previa.removeAttribute("src");
            previa.hidden = true;
            foto.reset();
        } catch {
            estado.textContent = "No se pudo actualizar tu foto. Revisa el archivo e inténtalo de nuevo.";
        } finally {
            guardar.disabled = archivo.disabled = false;
        }
    });
})();
