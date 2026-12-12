import * as React from 'react';
import { storyMedia } from './media';

const WAREHOUSES = { main: 'المخزن الرئيسي', karada: 'مخزن الكرادة' } as const;
type WarehouseId = keyof typeof WAREHOUSES;
const START: Record<WarehouseId, number> = { main: 120, karada: 36 };
const SHIPMENT = 48;
const PER_BOX = 12;

/** Scene 1: sample stock that the visitor changes. Nothing here calls the API. */
export function StockScene() {
  const [warehouse, setWarehouse] = React.useState<WarehouseId>('main');
  const [receivedBy, setReceivedBy] = React.useState<WarehouseId | null>(null);
  const stock = START[warehouse] + (receivedBy === warehouse ? SHIPMENT : 0);
  const fresh = receivedBy === warehouse ? SHIPMENT / PER_BOX : 0;
  const boxes = stock / PER_BOX;

  return (
    <section className="story-stock" aria-labelledby="stockTitle">
      <div className="story-panel">
        <h2 id="stockTitle">كل كرتونة لها مكان</h2>
        <p>وصلت شحنة. اختر المخزن واستلمها، فيتغيّر رصيده وحده.</p>

        <fieldset className="story-warehouses">
          <legend>المخزن</legend>
          {(Object.keys(WAREHOUSES) as WarehouseId[]).map((id) => (
            <label key={id}>
              <input type="radio" name="storyWarehouse" checked={warehouse === id} onChange={() => setWarehouse(id)} />
              <span>{WAREHOUSES[id]}</span>
            </label>
          ))}
        </fieldset>

        <p className="story-product">زيت طعام 1.5 لتر</p>
        <p className="story-count" aria-live="polite">
          <output id="storyStock" key={stock}>{stock}</output>
          <span>كرتونة في {WAREHOUSES[warehouse]}</span>
        </p>

        <div className="story-actions">
          <button
            type="button"
            id="storyReceive"
            className="story-button story-button-primary"
            disabled={receivedBy !== null}
            onClick={() => setReceivedBy(warehouse)}
          >
            {receivedBy ? 'تم استلام الشحنة' : `استلم ${SHIPMENT} كرتونة`}
          </button>
          {receivedBy && (
            <button type="button" id="storyReset" className="story-button" onClick={() => setReceivedBy(null)}>
              أعد المثال
            </button>
          )}
        </div>
        <p className="story-note">بيانات تجريبية. كل صندوق في الرسم = {PER_BOX} كرتونة.</p>
      </div>

      <div className="story-stage" aria-hidden="true">
        {storyMedia.carton && <img className="story-carton" src={storyMedia.carton} alt="" loading="lazy" />}
        <div className="story-stack">
          {Array.from({ length: boxes }, (_, i) => (
            <span key={i} className={i >= boxes - fresh ? 'story-box is-new' : 'story-box'} />
          ))}
        </div>
      </div>
    </section>
  );
}
