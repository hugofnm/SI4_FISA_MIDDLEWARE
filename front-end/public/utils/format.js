const prix = new Intl.NumberFormat("fr-FR", { style: "currency", currency: "EUR" });
const heure = new Intl.DateTimeFormat("fr-FR", { hour: "2-digit", minute: "2-digit" });
const pourcentage = new Intl.NumberFormat("fr-FR", { style: "percent", maximumFractionDigits: 1 });
const date = new Intl.DateTimeFormat("fr-FR", { day: "numeric", month: "long", year: "numeric" });

export function formaterPrix(montant) {
    return prix.format(Number(montant) || 0);
}

export function formaterHeure(valeur) {
    return heure.format(new Date(valeur));
}

// part dans [0, 1] -> « 15,8 % »
export function formaterPourcentage(part) {
    return pourcentage.format(Number(part) || 0);
}

export function formaterDate(valeur) {
    return date.format(new Date(valeur));
}

export function formaterCreneau(debut, fin) {
    return `${formaterHeure(debut)}–${formaterHeure(fin)}`;
}

// un créneau de livraison est désigné par sa fin (l'heure limite envoyée au COO et à PS7)
export const MINUTES_CRENEAU = 30;

export function formaterCreneauLivraison(fin) {
    const debut = new Date(new Date(fin).getTime() - MINUTES_CRENEAU * 60_000);
    return formaterCreneau(debut, fin);
}

export function formaterDuree(minimum, maximum) {
    return `${minimum}–${maximum} min`;
}

export function formaterPoids(kg) {
    return kg < 1 ? `${Math.round(kg * 1000)} g` : `${kg.toLocaleString("fr-FR", { maximumFractionDigits: 2 })} kg`;
}

export function formaterNombreArticles(nombre) {
    return `${nombre} article${nombre > 1 ? "s" : ""}`;
}
