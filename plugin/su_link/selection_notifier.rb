module SketchupLink
  # Sends the currently selected Panel or PanelContainer to the C# server
  # (POST /api/sketchup/selection) so the WebUI highlights it in the tree.
  #
  # SelectionObserver fires on the main thread and often emits onSelectionCleared
  # immediately before onSelectionBulkChange on a single click. A short debounce timer
  # collapses those bursts; a worker thread performs the HTTP request off the UI thread.
  module SelectionNotifier
    URL = URI('http://127.0.0.1:43126/api/sketchup/selection')
    DEBOUNCE_SECONDS = 0.05

    @outbox = Queue.new
    @worker = nil
    @timer_id = nil
    @last_payload = nil
    @server_unavailable = false

    class << self
      # ---- main thread ---------------------------------------------------------------

      def schedule
        UI.stop_timer(@timer_id) if @timer_id
        @timer_id = UI.start_timer(DEBOUNCE_SECONDS, false) do
          @timer_id = nil
          notify(Sketchup.active_model)
        end
      end

      def notify(model = Sketchup.active_model)
        return unless model

        payload = payload_for(model)
        return if payload == @last_payload

        @last_payload = payload
        start_worker
        @outbox << payload
      rescue StandardError => error
        puts "SketchUp Link: could not prepare selection update: #{error.class}: #{error.message}"
      end

      private

      def payload_for(model)
        selected = selected_object(model)
        if selected.is_a?(Hash) && selected[:face_id]
          owner = selected[:panel]
          { object_id: selected[:face_id], project_id: owner ? ProjectSync.project_of(owner, model) : nil }
        elsif selected.is_a?(Hash) && selected[:hole_id]
          drilling = selected[:drilling]
          owner = drilling&.panel
          { object_id: selected[:hole_id], project_id: owner ? ProjectSync.project_of(owner, model) : nil }
        elsif selected.is_a?(Hash) && selected[:shape_id]
          cutout = selected[:cutout]
          owner = cutout&.panel
          { object_id: selected[:shape_id], project_id: owner ? ProjectSync.project_of(owner, model) : nil }
        elsif selected.is_a?(Drilling)
          owner = selected.panel
          { object_id: selected.id, project_id: owner ? ProjectSync.project_of(owner, model) : nil }
        elsif selected.is_a?(Cutout)
          owner = selected.panel
          { object_id: selected.id, project_id: owner ? ProjectSync.project_of(owner, model) : nil }
        elsif selected
          { object_id: selected.id, project_id: ProjectSync.project_of(selected, model) }
        else
          { object_id: nil, project_id: nil }
        end
      end

      def selected_object(model)
        selection = model.selection
        return nil if selection.nil? || selection.empty?

        registry = SketchupLink.object_registry
        selection.each do |entity|
          next unless entity.is_a?(Sketchup::Group) && entity.valid?

          resolved = resolve_entity(entity, registry)
          return resolved if resolved
        end

        active_path = model.respond_to?(:active_path) ? model.active_path : nil
        if active_path
          active_owner = nil
          active_path.reverse_each do |entity|
            next unless entity.is_a?(Sketchup::Group) && entity.valid?

            resolved = resolve_entity(entity, registry)
            if resolved
              active_owner = resolved
              break
            end
          end

          if active_owner.is_a?(Panel)
            su_faces = selection.grep(Sketchup::Face).select(&:valid?)
            unless su_faces.empty?
              face_numbers = su_faces.map { |f| active_owner.face_number_for_entity(f) }.compact.uniq
              if face_numbers.length == 1
                return { face_id: "#{active_owner.id}:face:#{face_numbers.first}", panel: active_owner }
              end
            end
          end

          return active_owner if active_owner
        end

        nil
      end

      def resolve_entity(entity, registry)
        hole_id = entity.get_attribute(DICT_NAME, 'hole_id')
        drilling_id = entity.get_attribute(DICT_NAME, 'drilling_id')
        if hole_id && drilling_id
          drilling = registry.find_drilling(drilling_id)
          return { hole_id: hole_id, drilling: drilling } if drilling
        elsif drilling_id
          drilling = registry.find_drilling(drilling_id)
          return drilling if drilling
        end

        shape_id = entity.get_attribute(DICT_NAME, 'shape_id')
        cutout_id = entity.get_attribute(DICT_NAME, 'cutout_id')
        if shape_id && cutout_id
          cutout = registry.find_cutout(cutout_id)
          return { shape_id: shape_id, cutout: cutout } if cutout
        elsif cutout_id
          cutout = registry.find_cutout(cutout_id)
          return cutout if cutout
        end

        id = entity.get_attribute(DICT_NAME, 'id')
        registry.find(id) if id
      end

      # ---- worker thread -------------------------------------------------------------

      def start_worker
        return if @worker&.alive?

        @worker = Thread.new do
          Thread.current.name = 'SketchupLink selection' if Thread.current.respond_to?(:name=)
          worker_loop
        end
      end

      def worker_loop
        loop do
          payload = @outbox.pop
          begin
            loop { payload = @outbox.pop(true) }
          rescue ThreadError
            nil
          end
          post(payload)
        end
      rescue StandardError => error
        puts "SketchUp Link: selection worker stopped: #{error.class}: #{error.message}"
      end

      def post(payload)
        http = Net::HTTP.new(URL.host, URL.port)
        http.open_timeout = 0.5
        http.read_timeout = 2
        request = Net::HTTP::Post.new(URL.path, 'Content-Type' => 'application/json')
        request.body = JSON.generate(payload)
        response = http.request(request)
        @server_unavailable = false
        unless response.is_a?(Net::HTTPSuccess)
          puts "SketchUp Link: selection update rejected: #{response.code} #{response.body}"
        end
      rescue StandardError => error
        @last_payload = nil
        unless @server_unavailable
          puts "SketchUp Link: could not send selection update: #{error.message}"
          @server_unavailable = true
        end
      end
    end
  end
end
