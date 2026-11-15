export function ouvrirModale(dialogue) {
    return new Promise(resoudre => {
        const fermerSurFond = evenement => {
            if (evenement.target === dialogue) {
                dialogue.close("fermee");
            }
        };

        dialogue.addEventListener("click", fermerSurFond);
        dialogue.addEventListener("close", () => {
            dialogue.removeEventListener("click", fermerSurFond);
            resoudre(dialogue.returnValue || "fermee");
        }, { once: true });

        dialogue.returnValue = "";
        dialogue.showModal();
    });
}
