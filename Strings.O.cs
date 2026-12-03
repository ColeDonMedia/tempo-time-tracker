namespace Tempo;

// Columns: English | es | fr | de | pt | it | ja | zh | ko      (English text is the lookup key)
public static partial class Loc
{
    static readonly string[] RowsO =
    {
        // ---- invoicing without a project ----
        "No project (line items only)|Sin proyecto (solo líneas)|Sans projet (lignes uniquement)|Ohne Projekt (nur Positionen)|Sem projeto (só itens)|Senza progetto (solo voci)|プロジェクトなし（明細のみ）|无项目（仅明细行）|프로젝트 없음(항목만)",
        "Add a client to invoice.|Añada un cliente para facturar.|Ajoutez un client à facturer.|Legen Sie einen Kunden für die Rechnung an.|Adicione um cliente para faturar.|Aggiungi un cliente da fatturare.|請求するクライアントを追加してください。|请添加要开具发票的客户。|청구할 클라이언트를 추가하세요.",
        // ---- contacts, job sites, job status ----
        "BILLING CONTACT|CONTACTO DE FACTURACIÓN|CONTACT DE FACTURATION|RECHNUNGSKONTAKT|CONTATO DE FATURAMENTO|REFERENTE FATTURAZIONE|請求先担当者|账单联系人|청구 담당자",
        "PHONE|TELÉFONO|TÉLÉPHONE|TELEFON|TELEFONE|TELEFONO|電話|电话|전화",
        "Who receives the invoice|Quién recibe la factura|Qui reçoit la facture|Wer die Rechnung erhält|Quem recebe a fatura|Chi riceve la fattura|請求書の受取人|收取发票的人|청구서 수신자",
        "JOB STATUS|ESTADO DEL TRABAJO|ÉTAT DU CHANTIER|AUFTRAGSSTATUS|STATUS DO TRABALHO|STATO DEL LAVORO|作業ステータス|工作状态|작업 상태",
        "JOB SITE ADDRESS|DIRECCIÓN DE LA OBRA|ADRESSE DU CHANTIER|ADRESSE DES EINSATZORTS|ENDEREÇO DA OBRA|INDIRIZZO DEL CANTIERE|現場の住所|施工地址|작업 현장 주소",
        "JOB SITE|OBRA|CHANTIER|EINSATZORT|OBRA|CANTIERE|現場|施工地点|작업 현장",
        "Not set|Sin definir|Non défini|Nicht gesetzt|Não definido|Non impostato|未設定|未设置|설정 안 됨",
        "Lead|Posible cliente|Piste|Anfrage|Contato|Contatto|見込み|潜在客户|잠재 고객",
        "Scheduled|Programado|Planifié|Geplant|Agendado|Pianificato|予定済み|已安排|예정됨",
        "In progress|En curso|En cours|In Arbeit|Em andamento|In corso|進行中|进行中|진행 중",
        "Done|Hecho|Terminé|Erledigt|Concluído|Completato|完了|已完成|완료",
        // ---- payment methods ----
        "PAYMENTS|PAGOS|PAIEMENTS|ZAHLUNGEN|PAGAMENTOS|PAGAMENTI|お支払い|付款记录|결제 내역",
        "Mark {0} as unpaid? It has {1} in recorded payments. They are taken off the invoice, and Undo puts them back.|¿Marcar {0} como no pagada? Tiene {1} en pagos registrados. Se quitan de la factura y Deshacer los devuelve.|Marquer {0} comme non payée ? Elle a {1} de paiements enregistrés. Ils sont retirés de la facture, et Annuler les remet.|{0} als unbezahlt markieren? Erfasst sind {1} an Zahlungen. Sie werden von der Rechnung entfernt, und Rückgängig stellt sie wieder her.|Marcar {0} como não paga? Tem {1} em pagamentos registrados. Eles saem da fatura, e Desfazer os traz de volta.|Segnare {0} come non pagata? Ha {1} di pagamenti registrati. Vengono tolti dalla fattura e Annulla li rimette.|{0} を未払いに戻しますか？記録済みの入金 {1} が請求書から外れます。元に戻すで復元できます。|将 {0} 标记为未付款？已记录的付款 {1} 会从发票中移除，撤销可恢复。|{0}을(를) 미결제로 되돌릴까요? 기록된 결제 {1}이(가) 청구서에서 제거되며, 실행 취소로 복원할 수 있습니다.",
        "{0} marked as unpaid|{0} marcada como no pagada|{0} marquée comme non payée|{0} als unbezahlt markiert|{0} marcada como não paga|{0} segnata come non pagata|{0} を未払いに戻しました|{0} 已标记为未付款|{0} 미결제로 변경됨",
        "Payment removed|Pago quitado|Paiement retiré|Zahlung entfernt|Pagamento removido|Pagamento rimosso|入金を削除しました|付款已移除|결제 삭제됨",
        "Getting paid for work? Use a Venmo Business profile. Venmo's terms for personal profiles don't allow commercial payments.|¿Cobra por trabajo? Use un perfil Venmo Business. Las condiciones de Venmo no permiten pagos comerciales en perfiles personales.|Vous êtes payé pour votre travail ? Utilisez un profil Venmo Business. Les conditions de Venmo n’autorisent pas les paiements commerciaux sur un profil personnel.|Sie werden für Arbeit bezahlt? Nutzen Sie ein Venmo-Business-Profil. Die Venmo-Bedingungen erlauben auf privaten Profilen keine gewerblichen Zahlungen.|Recebe por trabalho? Use um perfil Venmo Business. Os termos do Venmo não permitem pagamentos comerciais em perfis pessoais.|Vieni pagato per un lavoro? Usa un profilo Venmo Business. I termini di Venmo non consentono pagamenti commerciali sui profili personali.|仕事の支払いを受け取りますか？Venmo Business プロフィールをご利用ください。Venmo の規約では、個人プロフィールでの商取引は認められていません。|收取工作款项？请使用 Venmo Business 资料。Venmo 的条款不允许个人资料用于商业付款。|일의 대가를 받으시나요? Venmo Business 프로필을 사용하세요. Venmo 약관상 개인 프로필로는 상업적 결제를 받을 수 없습니다.",
        "PAYMENT METHOD|MÉTODO DE PAGO|MODE DE PAIEMENT|ZAHLUNGSART|FORMA DE PAGAMENTO|METODO DI PAGAMENTO|支払い方法|付款方式|결제 수단",
        "Cash|Efectivo|Espèces|Bar|Dinheiro|Contanti|現金|现金|현금",
        "Check|Cheque|Chèque|Scheck|Cheque|Assegno|小切手|支票|수표",
        "Bank transfer|Transferencia bancaria|Virement bancaire|Banküberweisung|Transferência bancária|Bonifico|銀行振込|银行转账|계좌 이체",
        "Other|Otro|Autre|Sonstige|Outro|Altro|その他|其他|기타",
        // ---- line units ----
        "QTY|CANT.|QTÉ|MENGE|QTD.|QTÀ|数量|数量|수량",
        "Unit|Unidad|Unité|Einheit|Unidade|Unità|単位|单位|단위",
    };
}
