const prix = new Intl.NumberFormat("fr-FR", { style: "currency", currency: "EUR" });
const heure = new Intl.DateTimeFormat("fr-FR", { hour: "2-digit", minute: "2-digit" });
const date = new Intl.DateTimeFormat("fr-FR", { day: "numeric", month: "long", year: "numeric" });

export function formaterPrix(montant) {
    return prix.format(Number(montant) || 0);
}

export function formaterHeure(valeur) {
    return heure.format(new Date(valeur));
}

export function formaterDate(valeur) {
    return date.format(new Date(valeur));
}

export function formaterCreneau(debut, fin) {
    return `${formaterHeure(debut)}–${formaterHeure(fin)}`;
}

export function formaterDuree(minimum, maximum) {
    return `${minimum}–${maximum} min`;
}

export function formaterNombreArticles(nombre) {
    return `${nombre} article${nombre > 1 ? "s" : ""}`;
}
